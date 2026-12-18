# FixIt — hotkey text fixer for Windows

Select text (or just finish typing a line), press **Ctrl+Alt+F**, and the text is fixed in place:
wrong keyboard layout (`ghbdtn` → `привет`, `руддщ` → `hello`), typos, punctuation and capital letters.
Russian, Ukrainian and English, also mixed in one message. **Ctrl+Alt+Z** puts the original back.

> ⚠️ **Privacy:** the text you fix is sent to a third-party AI API (Google, Groq or OpenRouter,
> whichever is configured). Don't use it on passwords, secrets or anything you wouldn't paste into a chatbot.
> Free tiers of these services may use your requests to improve their models.

## Quick start

1. Put `FixIt.exe` in its own folder (for example `C:\Tools\FixIt\`) and run it. A green **F** appears in the tray
   and `config.json` is created next to the exe.
2. Get at least one free API key (2 minutes each, no card needed):
   - **Google Gemini** — https://aistudio.google.com/apikey
   - **Groq** — https://console.groq.com/keys
   - **OpenRouter** — https://openrouter.ai/settings/keys
3. Tray icon → **Settings** → paste the key(s) instead of `PASTE_..._KEY_HERE` → save → tray → **Reload settings**.
4. Select some text anywhere and press **Ctrl+Alt+F**.

Without any key, only the local layout fix runs (no typos/punctuation).

To start with Windows: press Win+R, type `shell:startup`, and put a shortcut to `FixIt.exe` there.

## How it works

1. Hotkey → the selected text is copied (your clipboard is saved first and restored after).
   If nothing is selected, the line up to the cursor is selected (Shift+Home).
2. **Local layout fix**: each word is converted EN↔RU / EN↔UA if the converted word is a real word
   (checked against word-frequency lists) and the original isn't.
3. **AI**: the text goes to the first working provider with a strict "fix, don't translate, return only the text" prompt.
   If a provider fails, times out (5 s) or hits its rate limit, the next one is tried.
4. The result is pasted over the selection. If every provider fails, a notification shows the error
   and **the text is not touched**.

## config.json

| Key | Meaning |
|---|---|
| `hotkey_fix`, `hotkey_undo` | e.g. `"ctrl+alt+f"`, `"ctrl+shift+f12"`. Works in any keyboard layout. |
| `languages` | `["ru", "uk", "en"]` — remove one to stop converting to it. |
| `providers` | Tried in order. Each has `name`, `enabled`, `base_url`, `model`, `api_key` (or `api_key_env` = name of an environment variable), `extra_body`. Any OpenAI-compatible API works. |
| `timeout_sec` / `total_timeout_sec` | Per provider / for the whole fallback chain. |
| `excluded_apps` | Exe names where the hotkey does nothing (terminals, games, password managers). |
| `use_ai`, `local_layout_fix` | Turn either step off. |
| `notify_success` | `false` = no "Fixed ✓" popup, only errors. |
| `restore_clipboard`, `restore_delay_ms` | Put your old clipboard back after pasting. |

## Free AI providers (checked December 2026)

| Provider | Default model | Free limits (approx.) |
|---|---|---|
| Google Gemini API | `gemini-3.5-flash-lite` | Free tier; exact limits per model are shown at https://aistudio.google.com/rate-limit |
| Groq | `openai/gpt-oss-120b` | ~30 req/min, ~1,000 req/day; very fast |
| OpenRouter | `google/gemma-4-31b-it:free`, `openrouter/free` | 20 req/min, 50 req/day (1,000/day after a one-time $10 top-up) |
| DeepSeek | — | No reliable free API tier (paid, but very cheap) — not included |

Limits change often. Run `python test_examples.py --providers` to see which ones answer with your keys.

## Limitations

- Password fields: blocked for classic Windows password boxes. Browsers don't expose this, but they don't
  allow copying from password fields either, so FixIt stops with "Nothing selected".
- Apps running as administrator can't see FixIt's hotkey unless FixIt also runs as administrator.
- Undo works in the same window within 5 minutes: it re-selects the pasted text with Shift+← and pastes the original.
- Only plain text clipboard content is saved/restored (images in the clipboard are lost after a fix).
- In some editors (e.g. VS Code), Ctrl+C with no selection copies the whole line.

## For developers

```powershell
pip install -r requirements.txt
python main.py                      # run from source (config.json next to main.py)
python test_examples.py             # offline tests of the layout fix
python test_examples.py --providers # ping each provider with your keys
python test_examples.py --ai        # full pipeline on all examples
.\build.ps1                         # -> dist\FixIt.exe
```

Logs: `fixit.log` next to the exe (errors and stats only, never your text).
