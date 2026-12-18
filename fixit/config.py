"""config.json handling. The file lives next to the .exe (or next to main.py)."""
from __future__ import annotations

import copy
import json
import os
import sys

DEFAULT_CONFIG = {
    "hotkey_fix": "ctrl+alt+f",
    "hotkey_undo": "ctrl+alt+z",
    "languages": ["ru", "uk", "en"],
    "use_ai": True,
    "local_layout_fix": True,
    "timeout_sec": 5,
    "total_timeout_sec": 12,
    "notify_success": True,
    "restore_clipboard": True,
    "restore_delay_ms": 400,
    "select_line_if_nothing_selected": True,
    "excluded_apps": [
        "cmd.exe", "powershell.exe", "pwsh.exe", "windowsterminal.exe", "wt.exe",
        "conhost.exe", "mintty.exe", "putty.exe", "keepass.exe", "keepassxc.exe",
        "1password.exe", "bitwarden.exe",
        "csgo.exe", "cs2.exe", "dota2.exe", "valorant.exe", "valorant-win64-shipping.exe",
        "leagueclient.exe", "league of legends.exe", "fortniteclient-win64-shipping.exe",
        "gta5.exe", "minecraft.exe", "javaw.exe", "robloxplayerbeta.exe"
    ],
    "providers": [
        {
            "name": "Gemini Flash-Lite",
            "enabled": True,
            "base_url": "https://generativelanguage.googleapis.com/v1beta/openai/",
            "model": "gemini-3.5-flash-lite",
            "api_key": "PASTE_GEMINI_KEY_HERE",
            "extra_body": {}
        },
        {
            "name": "Groq gpt-oss-120b",
            "enabled": True,
            "base_url": "https://api.groq.com/openai/v1",
            "model": "openai/gpt-oss-120b",
            "api_key": "PASTE_GROQ_KEY_HERE",
            "extra_body": {"reasoning_effort": "low"}
        },
        {
            "name": "OpenRouter Gemma 4 31B (free)",
            "enabled": True,
            "base_url": "https://openrouter.ai/api/v1",
            "model": "google/gemma-4-31b-it:free",
            "api_key": "PASTE_OPENROUTER_KEY_HERE",
            "extra_body": {}
        },
        {
            "name": "OpenRouter auto free router",
            "enabled": True,
            "base_url": "https://openrouter.ai/api/v1",
            "model": "openrouter/free",
            "api_key": "PASTE_OPENROUTER_KEY_HERE",
            "extra_body": {}
        },
        {
            "name": "Gemini Gemma 4 (try it)",
            "enabled": False,
            "base_url": "https://generativelanguage.googleapis.com/v1beta/openai/",
            "model": "gemma-4-31b-it",
            "api_key": "PASTE_GEMINI_KEY_HERE",
            "extra_body": {}
        }
    ]
}


def app_dir() -> str:
    if getattr(sys, "frozen", False):
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def config_path() -> str:
    return os.path.join(app_dir(), "config.json")


def key_is_set(provider: dict) -> bool:
    key = resolve_key(provider)
    return bool(key) and not key.startswith("PASTE_")


def resolve_key(provider: dict) -> str:
    """api_key from config, or from the environment variable named in api_key_env."""
    env = provider.get("api_key_env")
    if env and os.environ.get(env):
        return os.environ[env]
    return provider.get("api_key", "") or ""


def load_config() -> dict:
    path = config_path()
    if not os.path.exists(path):
        save_config(DEFAULT_CONFIG)
        return copy.deepcopy(DEFAULT_CONFIG)
    with open(path, encoding="utf-8-sig") as f:
        user = json.load(f)
    cfg = copy.deepcopy(DEFAULT_CONFIG)
    cfg.update(user)
    return cfg


def save_config(cfg: dict) -> None:
    with open(config_path(), "w", encoding="utf-8") as f:
        json.dump(cfg, f, ensure_ascii=False, indent=2)
