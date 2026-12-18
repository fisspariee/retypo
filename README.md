# Retypo — hotkey text fixer for Windows

Select text (or just finish typing a line), press **Ctrl+Alt+F**, and the text is fixed in place:
wrong keyboard layout (`ghbdtn` → `привет`, `руддщ` → `hello`), typos, punctuation and capital letters.
Russian, Ukrainian and English, also mixed in one message. **Ctrl+Alt+Z** puts the original back.

Written in C# (.NET 10, WinForms). One small `Retypo.exe` that lives in the tray.

> ⚠️ **Privacy:** the text you fix is sent to a third-party AI API (Google, Groq or OpenRouter,
> whichever is configured). Don't use it on passwords, secrets or anything you wouldn't paste into a chatbot.
> Free tiers of these services may use your requests to improve their models.

## Quick start

1. Put `Retypo.exe` in its own folder (for example `C:\Tools\Retypo\`) and run it. A green **F** appears in the tray
   and `config.json` is created next to the exe.
   The small build needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0);
   the `-SelfContained` build runs anywhere without it.
2. Get at least one free API key (2 minutes each, no card needed):
   - **Google Gemini** — https://aistudio.google.com/apikey
   - **Groq** — https://console.groq.com/keys
   - **OpenRouter** — https://openrouter.ai/settings/keys
3. On first run the settings window opens on the **Нейросети** (AI) page: paste the key, press **Проверить** (Test),
   then **Сохранить** (Save). Later, click the tray icon to open the settings again.
4. Select some text anywhere and press **Ctrl+Alt+F**.

Without any key, only the local layout fix runs (no typos/punctuation).

## Settings window

Click the tray icon (or tray menu → **Настройки…**). The window is a clean monochrome dashboard:
soft grey background, white rounded cards, charcoal accents, light/dark theme. The interface is in Russian.
Changes are saved and applied as you make them, there is no Save button.

- **Обзор** — fixes today / all time, average time, success rate, a 7- or 30-day bar chart, hotkeys,
  the most used AI, and a table of recent fixes. Stats live in `stats.json` next to the exe and never contain your text,
  only the time, app name, provider, length and duration.
- **Основное** — hotkeys (click the box and press a new combination), what to fix, capital letters,
  languages, start with Windows, timeouts.
- **Нейросети** — the provider list in priority order: add from presets (Gemini, Groq, OpenRouter, any OpenAI-compatible API),
  click a row to paste a key, pick a model from the provider's list, test it with one click.
- **Исключения** — apps where the hotkey does nothing; pick from running programs.
- **Проверка** — a box to try the fixer with the current settings.
- **О программе** — privacy note and links.

The previous Windows 11 style design is kept in the `design-win11` tag.

![Dashboard, light theme](docs/dashboard-light.png)
![AI providers, dark theme](docs/settings-ai-dark.png)
![General settings, light theme](docs/settings-general-light.png)

## How it works

1. Hotkey → the selected text is copied (your clipboard is saved first and restored after).
   If nothing is selected, the line up to the cursor is selected (Shift+Home).
2. **Local layout fix**: each word is converted EN↔RU / EN↔UA if the converted word is a real word
   and the original isn't. Word frequencies come from the [wordfreq](https://github.com/rspeer/wordfreq)
   lists (en/ru/uk, embedded in the exe, ~20 MB of RAM).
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
| `capitalization` | `"auto"` = capital letters by the rules, `"keep"` = leave case as typed, `"lower"` = everything lowercase. |
| `notify_success` | `false` = no "Fixed ✓" popup, only errors. |
| `restore_clipboard`, `restore_delay_ms` | Put your old clipboard back after pasting. |

## Free AI providers (checked December 2026)

| Provider | Default model | Free limits (approx.) |
|---|---|---|
| Google Gemini API | `gemini-3.1-flash-lite` | Free tier; exact limits per model are shown at https://aistudio.google.com/rate-limit |
| Groq | `openai/gpt-oss-120b` | ~30 req/min, ~1,000 req/day; very fast |
| OpenRouter | `google/gemma-4-31b-it:free`, `openrouter/free` | 20 req/min, 50 req/day (1,000/day after a one-time $10 top-up) |
| DeepSeek | — | No reliable free API tier (paid, but very cheap) — not included |

Limits change often. `dotnet run --project Retypo.Tests -- --providers` shows which ones answer with your keys.

## Safety

- Password fields are detected through Windows UI Automation (works in most apps and browsers) and skipped.
- Apps in `excluded_apps` are skipped.
- If you switch windows while the AI is answering, nothing is pasted.

## Limitations

- Apps running as administrator don't see Retypo's keystrokes unless Retypo also runs as administrator.
- Undo works in the same window within 5 minutes: it re-selects the pasted text with Shift+← and pastes the original.
- In some editors (e.g. VS Code), Ctrl+C with no selection copies the whole line.

## For developers

```powershell
dotnet run --project Retypo.Tests                    # offline tests of the layout fix
dotnet run --project Retypo.Tests -- --providers     # ping each provider (uses .\config.json)
dotnet run --project Retypo.Tests -- --ai            # full pipeline on all examples
dotnet run --project Retypo.Tests -- --screens out   # render every settings page (light + dark) to PNG
dotnet run --project Retypo.Tests -- --icon out      # regenerate app.ico + PNG previews (copy app.ico to Retypo/)
.\build.ps1                                         # -> dist\Retypo.exe (~4 MB, needs .NET 10 Desktop Runtime)
.\build.ps1 -SelfContained                          # -> dist\Retypo.exe that runs without .NET installed
python tools\export_wordlists.py                    # regenerate Retypo\Data\*.tsv.gz (pip install wordfreq)
```

Logs: `retypo.log` next to the exe (errors and stats only, never your text).

Word lists: [wordfreq](https://github.com/rspeer/wordfreq) by Robyn Speer, data under CC BY-SA 4.0.
