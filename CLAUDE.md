# Project: "FixIt" — hotkey text fixer for Windows

## Goal
A small background app for Windows. I select text (or just finish typing a line),
press a hotkey, and the text gets fixed in place:
1. Wrong keyboard layout (e.g. "ghbdtn" -> "привет", "руддщ" -> "hello")
2. Typos
3. Punctuation (commas, periods, capital letters)
Languages: Russian, Ukrainian, English (often mixed in one message).

## Tech stack (suggestion, change if you have a better idea)
- Python 3
- `keyboard` or `pynput` for the global hotkey
- `pyperclip` for clipboard
- `pystray` + `Pillow` for a tray icon (Enable/Disable, Settings, Quit)
- `requests` (or the `openai` package) to call the AI model
- PyInstaller to build a single .exe at the end

## How it works
1. User presses the hotkey (default: Ctrl+Alt+F, configurable).
2. Save the current clipboard content so it can be restored later.
3. Send Ctrl+C to copy the selected text.
   - If nothing is selected: select the current line (Shift+Home) and copy that.
4. Local pre-step: layout fix.
   - Build EN<->RU and EN<->UA keyboard maps (include Ukrainian і ї є ґ).
   - For each word: if it looks like gibberish in its script but is a real word
     after converting the layout, convert it.
5. Send the text to an AI model with a strict prompt:
   "Fix keyboard layout mistakes, typos and punctuation. Languages: ru/uk/en.
    Keep the meaning, slang and style. Do not translate. Do not add anything.
    Return ONLY the corrected text."
6. Put the result in the clipboard, send Ctrl+V to replace the text.
7. Restore the original clipboard.
8. Undo hotkey (e.g. Ctrl+Alt+Z): put back the original text from before the fix.

## AI provider
- I want to use FREE APIs. Please research which free tiers currently exist and
  work well for Russian/Ukrainian (candidates to check: Google Gemini API free tier
  incl. Gemma models, Groq, OpenRouter free models, DeepSeek).
- Use an OpenAI-compatible client so the provider is just config:
  base_url, model, api_key.
- Support a list of providers with fallback: if one fails / hits rate limit,
  try the next one.
- Timeout ~5 sec. On error: show a small Windows notification, don't touch the text.

## Config
- config.json next to the .exe: hotkeys, providers list, API keys, enabled languages.
- API keys must NOT be hardcoded in the code.

## Safety / UX
- Don't run in password fields if possible, and add an "excluded apps" list
  (games, terminals) where the hotkey does nothing.
- Show a short tray notification "Fixed ✓" or the error.
- Note in README: the text is sent to a third-party API.

## Testing
Make a test script with examples and check the output, e.g.:
- "ghbdtn rfr ltkf" -> "Привет, как дела?"
- "ну я хз че делать завтра пойдем гулять" -> fixed punctuation
- "руддщ bro" -> "hello bro"
- Ukrainian: "ghbdsn ,hfnt" -> "Привіт, брате"
- Mixed ru + en words in one sentence

## Steps
1. Minimal script: hotkey -> copy -> print selected text. 
2. Add AI call + paste back.
3. Add local layout fix.
4. Add config, fallback providers, undo.
5. Tray icon + notifications.
6. Build .exe with PyInstaller, write a short README.
Ask me before each big step if something is unclear.
