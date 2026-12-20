# Retypo — text fixer for Windows

- **While you type:** a word typed in the wrong layout (`ghbdtn` → `привет`, `руддщ` → `hello`, `ghbdsn` → `привіт`)
  is changed right after the space, and the keyboard layout is switched, like Punto Switcher. Works offline.
- **With a hotkey:** press **Ctrl+Alt+F** to fix the selected text, or the whole text in the field if nothing is selected:
  layout, typos, punctuation and capital letters (`превет кок дела што делаеш` → `Привет, как дела? Что делаешь?`).

Russian, Ukrainian and English, also mixed in one message. **Ctrl+Alt+Z** puts the original back
(also right after an automatic layout switch; that word is then never switched again).
The interface is in Russian, Ukrainian or English.

Written in C# (.NET 10, WinForms). One small `Retypo.exe` that lives in the tray, a 150 KB installer that downloads
everything it needs, and signed automatic updates.

> ⚠️ **Privacy:** the text you fix is sent to a third-party AI API (Google, Groq or OpenRouter,
> whichever is configured). Don't use it on passwords, secrets or anything you wouldn't paste into a chatbot.
> Free tiers of these services may use your requests to improve their models.

## Download

**[RetypoSetup.exe — latest release](https://github.com/fisspariee/retypo/releases/latest)** (Windows 10/11).
The source code is this repository; every release also has it as a zip. License: [LICENSE.txt](LICENSE.txt).

## Quick start

1. Download **RetypoSetup.exe** from the [latest release](https://github.com/fisspariee/retypo/releases/latest)
   and run it. It downloads the latest Retypo from GitHub and, if missing, the
   [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) from Microsoft, checks their signatures
   and installs into **Program Files** (or, if you pick "Только для меня", into your profile without admin rights).
   The Retypo icon appears in the tray.
2. Get at least one free API key (2 minutes each, no card needed):
   - **Google Gemini** — https://aistudio.google.com/apikey
   - **Groq** — https://console.groq.com/keys
   - **OpenRouter** — https://openrouter.ai/settings/keys
3. On first run the settings window opens on the **Нейросети** (AI) page: paste the key, press **Проверить** (Test),
   then **Сохранить** (Save). Later, click the tray icon to open the settings again.
4. Press **Ctrl+Alt+F** in any text field. No need to select anything: Retypo takes the whole text of the field
   (or only the selection, if there is one).

Without any key, only the local layout fix runs (no typos/punctuation).

## Installer

`RetypoSetup.exe` targets .NET Framework 4.8, which ships with every Windows 10/11, so it runs on a clean PC.
Same monochrome look as the app (follows the Windows light/dark setting), in Russian:

1. **Приветствие** — the latest version (from the signed release description) and what will be downloaded.
2. **Соглашение** — license agreement; "Next" stays off until you accept it.
3. **Папка** — "for all users" (`C:\Program Files\Retypo`, needs admin, the exe can't be swapped by other programs)
   or "only for me" (`%LOCALAPPDATA%\Programs\Retypo`, no admin, silent updates), plus a folder picker with a free-space check.
4. **Параметры** — desktop shortcut, start with Windows, how to update (auto / ask / never).
5. **Установка** — step-by-step progress; only the Program Files part runs elevated, the per-user part runs as you.
6. **Готово** — "Run Retypo" checkbox.

It also registers Retypo in *Settings → Apps* (uninstall entry with icon, version and size).
Uninstalling closes Retypo, removes its files, shortcuts and autostart entry, and optionally your settings and keys.
Running the installer again updates an existing install in place and keeps your settings.

![Installer](docs/setup-welcome.png)

## Updates

Retypo checks GitHub shortly after start and then every 6 hours (setting on the **О программе** page,
or `update_mode` in config.json):

- **Автоматически** — downloads and installs by itself. In a per-user install Retypo just restarts;
  in Program Files Windows asks for admin rights once you click the notification.
- **Спрашивать** (default) — a notification says a new version is out; you install it from the settings.
- **Не проверять** — never contacts GitHub; there's a "Check now" button.

### Why updates are safe

- Every release has `retypo-release.txt` (version, size and SHA-256 of each file) and `retypo-release.sig`,
  an ECDSA P-256 signature made with the developer's private key, which never leaves their PC.
  The app and the installer carry only the public key and refuse anything that doesn't match,
  so a hijacked GitHub account or a tampered download can't push a different exe.
- Only newer versions are accepted (no downgrade attacks), only known file names, HTTPS only, size limits on every download.
- An elevated update copies the files into the protected folder first and checks them again there
  before swapping, so nothing can change them between the check and the install.
- The .NET runtime is checked against the SHA-512 in Microsoft's official release list and its Microsoft Authenticode signature.
- Settings and API keys live in `%APPDATA%\Retypo` (only your account can read them), never in the install folder.
- No telemetry: the only network calls are to the AI provider you configured and to GitHub for updates.

The exes are not Authenticode-signed (that needs a paid certificate), so SmartScreen may say "Windows protected your PC"
the first time: click **More info → Run anyway**.

## Settings window

Click the tray icon (or tray menu → **Настройки…**). The window is a clean monochrome dashboard:
soft grey background, white rounded cards, charcoal accents, light/dark theme. The interface language follows Windows and can be changed on the **Основное / General** page
(the installer also asks). Changes are saved and applied as you make them, there is no Save button.

- **Обзор** — fixes today / all time, average time, success rate, a 7- or 30-day bar chart, hotkeys,
  the most used AI, and a table of recent fixes. Stats live in `stats.json` (in `%APPDATA%\Retypo`) and never contain your text,
  only the time, app name, provider, length and duration.
- **Основное** — hotkeys (click the box and press a new combination), layout fix while typing,
  what to fix, what to do when nothing is selected (whole text / line / nothing), capital letters,
  languages, interface language, start with Windows, timeouts. On first run the text languages are taken from
  the keyboard layouts installed in Windows.
- **Нейросети** — the provider list in priority order: add from presets (Gemini, Groq, OpenRouter, any OpenAI-compatible API),
  click a row to paste a key, pick a model from the provider's list, test it with one click.
- **Исключения** — apps where the hotkey does nothing; pick from running programs.
- **Проверка** — a box to try the fixer with the current settings.
- **О программе** — version, updates (check now, install, auto / ask / never), privacy note and links.

The previous Windows 11 style design is kept in the `design-win11` tag.

![Dashboard, light theme](docs/dashboard-light.png)
![Dashboard, dark theme](docs/dashboard-dark.png)
![AI providers, dark theme](docs/settings-ai-dark.png)
![General settings, light theme](docs/settings-general-light.png)

## How it works

1. Hotkey → the selected text is copied (your clipboard is saved first and restored after).
   If nothing is selected, the whole text in the field is taken (Ctrl+A, up to 4000 characters; in code editors
   only the line up to the cursor). This can be changed to "line up to the cursor" or "do nothing".
2. **Local layout fix**: each word is converted EN↔RU / EN↔UA if the converted word is a real word
   and the original isn't. Word frequencies come from the [wordfreq](https://github.com/rspeer/wordfreq)
   lists (en/ru/uk, embedded in the exe, ~20 MB of RAM).
3. **AI**: the text goes to the first working provider with a strict "fix, don't translate, return only the text" prompt.
   If a provider fails, times out (5 s) or hits its rate limit, the next one is tried.
4. The result is pasted over the selection. If every provider fails, a notification shows the error
   and **the text is not touched**.

## config.json

Lives in `%APPDATA%\Retypo\config.json` for an installed copy. A portable copy keeps it next to the exe:
just put a `config.json` (or an empty file named `portable`) beside `Retypo.exe`.
If the file ever gets corrupted, Retypo keeps a copy (`config.broken-….json`) before starting with defaults, so your keys aren't lost.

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
| `update_mode` | `"auto"`, `"ask"` (default) or `"off"`. |

## Free AI providers (checked December 2026)

| Provider | Default model | Free limits (approx.) |
|---|---|---|
| Google Gemini API | `gemini-3.1-flash-lite` | Free tier; exact limits per model are shown at https://aistudio.google.com/rate-limit |
| Groq | `openai/gpt-oss-120b` | ~30 req/min, ~1,000 req/day; very fast |
| OpenRouter | `google/gemma-4-31b-it:free`, `openrouter/free` (off by default: often rate-limited) | 20 req/min, 50 req/day (1,000/day after a one-time $10 top-up) |
| DeepSeek | — | No reliable free API tier (paid, but very cheap) — not included |

Limits change often. `dotnet run --project Retypo.Tests -- --providers` shows which ones answer with your keys.

### Layout fix while typing

A low-level keyboard hook watches the letters of the current word, as keys (not text), only in text fields
(checked through UI Automation; never in password fields, read-only fields or excluded apps).
When you press space, the word is checked against the en/ru/uk word lists: if it isn't a real word in the
current layout but is one in another enabled layout, it is erased and retyped, and that layout is switched on.
Short words (1–2 letters) are switched only when the previous word was in that language; at the start of a
sentence they wait, and when the next longer word shows the language ("ye z [p xt ltkfnm" → "ну я хз че делать"),
up to four words before it are fixed together. Words that are Russian and Ukrainian at once ("там") follow the
Cyrillic language you used last. Words with digits,
words after a mouse click or an arrow key, and anything typed with Ctrl/Alt are left alone.
Search boxes that report the highlighted suggestion as focused (Discord, Spotify) keep working until you click,
press Tab/Esc or switch windows. Tested by pressing real keys (`tools/typing-suite.ps1`, `tools/negative-tests.ps1`)
in Notepad, Chrome, Edge, Spotify, Discord and Figma, plus a password field and a game-like window where nothing may change.
Keys typed while a word is being fixed are held for that moment and typed right after it, so fast typing never
lands in the middle of a fix, and the keyboard hook never waits for the text-field check.
Minecraft Java Edition has no text fields Windows can see: there Retypo follows the chat instead (T or / opens it,
Enter or Esc closes it) and leaves walking and jumping alone.
The typed words are kept only in memory, for the current word, and never saved or sent anywhere.

## Safety

- Password fields are detected through Windows UI Automation (works in most apps and browsers) and skipped.
- Apps in `excluded_apps` are skipped.
- If you switch windows while the AI is answering, nothing is pasted.

## Limitations

- Apps running as administrator don't see Retypo's keystrokes unless Retypo also runs as administrator.
- Undo works in the same window within 5 minutes: it re-selects the pasted text with Shift+← and pastes the original.
- Code editors (VS Code, Visual Studio, Notepad++, JetBrains) copy the whole line on Ctrl+C with no selection;
  Retypo detects that and selects the line up to the cursor instead, so the line isn't duplicated.

## For developers

```powershell
dotnet run --project Retypo.Tests                    # offline tests of the layout fix
dotnet run --project Retypo.Tests -- --providers     # ping each provider (uses .\config.json)
dotnet run --project Retypo.Tests -- --ai            # full pipeline on all examples
dotnet run --project Retypo.Tests -- --screens out   # render every settings page (light + dark) to PNG
dotnet run --project Retypo.Tests -- --icon out      # regenerate app.ico + PNG previews (copy app.ico to Retypo/)
dotnet run --project Retypo.Tests -- --release-tests # signature checks (needs the signing key)
.\build.ps1                                         # -> dist\Retypo.exe (~4 MB) + dist\RetypoSetup.exe (~150 KB)
.\build.ps1 -SelfContained                          # -> dist\Retypo.exe that runs without .NET installed
python tools\export_wordlists.py                    # regenerate Retypo\Data\*.tsv.gz (pip install wordfreq)
dist\RetypoSetup.exe --screens out                  # render every installer page to PNG
```

### Publishing a release

```powershell
dotnet run --project Retypo.Tests -- --release-keygen   # once: makes %USERPROFILE%\.retypo-signing\release-key.json
.\release.ps1 -Version 2.5.0 -Notes "Что нового"      # build, sign, upload to GitHub
```

Back up `release-key.json` somewhere safe and never commit it: without it you can't publish updates that
existing installs will accept, and anyone who has it can. Bump `<Version>` in `Retypo\Retypo.csproj` and
`Setup\RetypoSetup.csproj` first. For testing, `RETYPO_RELEASES=http://127.0.0.1:PORT` points the app and the installer
at a local server with the same layout as GitHub releases (files must still be signed).

Logs: `%APPDATA%\Retypo\retypo.log` (errors and stats only, never your text); installer: `%TEMP%\RetypoSetup.log`.

Word lists: [wordfreq](https://github.com/rspeer/wordfreq) by Robyn Speer, data under CC BY-SA 4.0.
