"""FixIt: global hotkey -> copy -> fix -> paste back. Lives in the tray."""
from __future__ import annotations

import logging
import os
import queue
import threading
import time

import keyboard
import pyperclip
import pystray
from PIL import Image, ImageDraw, ImageFont

from . import ai, winutil
from .config import app_dir, config_path, key_is_set, load_config
from .layout import fix_layout

log = logging.getLogger("fixit")

# US scan codes, so hotkeys and Ctrl+C/V work whatever layout is active
# (the `keyboard` library resolves letter names through the current layout).
_SCAN = {c: 16 + i for i, c in enumerate("qwertyuiop")}
_SCAN.update({c: 30 + i for i, c in enumerate("asdfghjkl")})
_SCAN.update({c: 44 + i for i, c in enumerate("zxcvbnm")})
_SCAN.update({c: 2 + i for i, c in enumerate("1234567890")})
_SCAN.update({f"f{i}": 58 + i for i in range(1, 11)})
_SCAN.update({"f11": 87, "f12": 88})

CTRL_C = ["ctrl", _SCAN["c"]]
CTRL_V = ["ctrl", _SCAN["v"]]


def parse_hotkey(text: str) -> list:
    keys = []
    for part in text.lower().replace(" ", "").split("+"):
        keys.append(_SCAN.get(part, part))
    return keys


def _wait_modifiers_released(timeout=1.0):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if not any(keyboard.is_pressed(m) for m in ("ctrl", "alt", "shift", "windows")):
            return
        time.sleep(0.01)
    keyboard.stash_state()  # force-release whatever is still held


def _copy_selection(timeout=0.5) -> str | None:
    """Send Ctrl+C, return the copied text or None if the clipboard didn't change."""
    seq = winutil.clipboard_seq()
    keyboard.send(CTRL_C)
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if winutil.clipboard_seq() != seq:
            time.sleep(0.03)
            try:
                return pyperclip.paste()
            except Exception:  # noqa: BLE001
                return None
        time.sleep(0.01)
    return None


def _split_ws(s: str):
    core = s.strip()
    if not core:
        return s, "", ""
    start = s.index(core)
    return s[:start], core, s[start + len(core):]


def _make_icon(enabled=True) -> Image.Image:
    img = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    color = (46, 160, 67, 255) if enabled else (130, 130, 130, 255)
    d.rounded_rectangle((2, 2, 62, 62), radius=14, fill=color)
    try:
        font = ImageFont.truetype("segoeuib.ttf", 44)
    except OSError:
        font = ImageFont.load_default()
    d.text((32, 33), "F", fill="white", font=font, anchor="mm")
    return img


class FixIt:
    def __init__(self):
        self.cfg = load_config()
        self.enabled = True
        self.jobs: queue.Queue = queue.Queue()
        self.busy = threading.Lock()
        self.last = None  # dict(original, fixed, hwnd, time)
        self.icon: pystray.Icon | None = None
        self._hotkeys = []

    # ------------------------------------------------------------ hotkeys
    def register_hotkeys(self):
        for h in self._hotkeys:
            try:
                keyboard.remove_hotkey(h)
            except (KeyError, ValueError):
                pass
        self._hotkeys = [
            keyboard.add_hotkey(parse_hotkey(self.cfg["hotkey_fix"]), lambda: self._enqueue("fix"),
                                suppress=True),
            keyboard.add_hotkey(parse_hotkey(self.cfg["hotkey_undo"]), lambda: self._enqueue("undo"),
                                suppress=True),
        ]

    def _enqueue(self, job):
        # Never do work inside the keyboard hook: just hand it to the worker.
        if self.jobs.qsize() == 0:
            self.jobs.put(job)

    def worker(self):
        while True:
            job = self.jobs.get()
            with self.busy:
                try:
                    if job == "fix":
                        self.do_fix()
                    elif job == "undo":
                        self.do_undo()
                except Exception as e:  # noqa: BLE001
                    log.exception("job failed")
                    self.notify(f"Error: {e}")

    # ------------------------------------------------------------ helpers
    def notify(self, msg, title="FixIt"):
        log.info("notify: %s", msg)
        if self.icon:
            try:
                self.icon.notify(msg, title)
            except Exception:  # noqa: BLE001
                pass

    def _blocked(self) -> str | None:
        if not self.enabled:
            return "disabled"
        proc = winutil.foreground_process_name()
        if proc and proc in [a.lower() for a in self.cfg.get("excluded_apps", [])]:
            return f"excluded app {proc}"
        if winutil.focused_is_password():
            return "password field"
        return None

    def _paste(self, text: str, saved_clip: str | None):
        pyperclip.copy(text)
        time.sleep(0.03)
        keyboard.send(CTRL_V)
        if self.cfg.get("restore_clipboard", True) and saved_clip is not None:
            time.sleep(self.cfg.get("restore_delay_ms", 400) / 1000)
            try:
                pyperclip.copy(saved_clip)
            except Exception:  # noqa: BLE001
                pass

    # ------------------------------------------------------------ actions
    def do_fix(self):
        reason = self._blocked()
        if reason:
            log.info("skipped: %s", reason)
            return
        _wait_modifiers_released()
        hwnd = winutil.foreground_window()
        try:
            saved = pyperclip.paste()
        except Exception:  # noqa: BLE001
            saved = None

        text = _copy_selection()
        if not text and self.cfg.get("select_line_if_nothing_selected", True):
            keyboard.send("shift+home")
            time.sleep(0.05)
            text = _copy_selection()
        if not text or not text.strip():
            if saved is not None:
                pyperclip.copy(saved)
            self.notify("Nothing selected")
            return

        lead, core, trail = _split_ws(text)
        fixed = core
        if self.cfg.get("local_layout_fix", True):
            fixed = fix_layout(fixed, self.cfg.get("languages", ["ru", "uk", "en"]))
        provider = "local"
        if self.cfg.get("use_ai", True):
            try:
                fixed, provider = ai.correct(fixed, self.cfg)
            except ai.NoProviders:
                provider = "local only, no API key"
            except ai.AllProvidersFailed as e:
                if saved is not None:
                    pyperclip.copy(saved)
                self.notify(f"Not fixed: {str(e)[:200]}")
                return  # don't touch the text

        result = lead + fixed + trail
        if result == text:
            if saved is not None:
                pyperclip.copy(saved)
            self.notify("Already correct ✓")
            return
        self._paste(result, saved)
        self.last = {"original": text, "fixed": result, "hwnd": hwnd, "time": time.time()}
        log.info("fixed %d chars via %s", len(text), provider)
        if self.cfg.get("notify_success", True):
            self.notify(f"Fixed ✓ ({provider})")

    def do_undo(self):
        if not self.last:
            self.notify("Nothing to undo")
            return
        if winutil.foreground_window() != self.last["hwnd"] or time.time() - self.last["time"] > 300:
            self.notify("Undo works only in the same window, within 5 minutes")
            return
        _wait_modifiers_released()
        try:
            saved = pyperclip.paste()
        except Exception:  # noqa: BLE001
            saved = None
        # The cursor sits right after the pasted text: select it back, then paste the original.
        n = len(self.last["fixed"].replace("\r\n", "\n"))
        for _ in range(n):
            keyboard.send("shift+left")
        time.sleep(0.05)
        self._paste(self.last["original"], saved)
        self.last = None
        self.notify("Restored original text")

    # ------------------------------------------------------------ tray
    def _toggle(self, icon, item):
        self.enabled = not self.enabled
        icon.icon = _make_icon(self.enabled)
        self.notify("Enabled" if self.enabled else "Disabled")

    def _open_settings(self, icon, item):
        os.startfile(config_path())

    def _reload(self, icon, item):
        try:
            self.cfg = load_config()
            self.register_hotkeys()
            n = sum(1 for p in self.cfg["providers"] if p.get("enabled", True) and key_is_set(p))
            self.notify(f"Settings reloaded, {n} AI provider(s) ready")
        except Exception as e:  # noqa: BLE001
            self.notify(f"config.json error: {e}")

    def _quit(self, icon, item):
        keyboard.unhook_all()
        icon.stop()

    def run(self):
        logging.basicConfig(
            filename=os.path.join(app_dir(), "fixit.log"), level=logging.INFO,
            format="%(asctime)s %(levelname)s %(message)s", encoding="utf-8")
        self.register_hotkeys()
        threading.Thread(target=self.worker, daemon=True).start()
        menu = pystray.Menu(
            pystray.MenuItem("Enabled", self._toggle, checked=lambda i: self.enabled, default=True),
            pystray.MenuItem("Settings (config.json)", self._open_settings),
            pystray.MenuItem("Reload settings", self._reload),
            pystray.MenuItem("Open folder", lambda i, it: os.startfile(app_dir())),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Quit", self._quit),
        )
        self.icon = pystray.Icon("FixIt", _make_icon(), f"FixIt ({self.cfg['hotkey_fix']})", menu)

        def setup(icon):
            icon.visible = True
            n = sum(1 for p in self.cfg["providers"] if p.get("enabled", True) and key_is_set(p))
            if self.cfg.get("use_ai", True) and n == 0:
                self.notify("No API key yet: open Settings and paste a free key. Layout fix works.")
            else:
                self.notify(f"Running. Select text and press {self.cfg['hotkey_fix'].title()}")

        self.icon.run(setup)


def main():
    FixIt().run()
