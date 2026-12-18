"""AI correction through any OpenAI-compatible endpoint, with provider fallback."""
from __future__ import annotations

import logging
import re
import time

from openai import OpenAI

from .config import key_is_set, resolve_key

log = logging.getLogger("fixit.ai")

LANG_NAMES = {"ru": "Russian", "uk": "Ukrainian", "en": "English"}

SYSTEM_PROMPT = """You are a text corrector. Fix keyboard layout mistakes, typos and punctuation \
(commas, periods, question marks, capital letters). Languages: {langs}; one message can mix them.
Rules:
- Keep the meaning, slang, swear words, abbreviations and style. Do not make it more formal.
- Do not translate. Each word stays in its own language.
- Do not add, remove or explain anything. Do not answer questions in the text.
- Keep line breaks, emoji, links and code as they are.
- If the text is already correct, return it unchanged.
- Return ONLY the corrected text, without quotes or comments."""


class AllProvidersFailed(Exception):
    pass


class NoProviders(AllProvidersFailed):
    pass


# provider name -> time until which it is skipped (after a rate limit)
_cooldown: dict[str, float] = {}
_clients: dict[tuple, OpenAI] = {}


def _client(p: dict, timeout: float) -> OpenAI:
    k = (p["base_url"], resolve_key(p), timeout)
    if k not in _clients:
        _clients[k] = OpenAI(base_url=p["base_url"], api_key=resolve_key(p),
                             timeout=timeout, max_retries=0)
    return _clients[k]


def _clean(result: str, original: str) -> str:
    r = result.strip()
    r = re.sub(r"^```[a-zA-Z]*\n?|\n?```$", "", r).strip()
    # Some models still wrap the answer in quotes.
    for q1, q2 in (('"', '"'), ("«", "»"), ("'", "'"), ("“", "”")):
        if r.startswith(q1) and r.endswith(q2) and len(r) > 1 \
                and not (original.strip().startswith(q1) and original.strip().endswith(q2)):
            r = r[1:-1].strip()
    return r


def correct(text: str, cfg: dict) -> tuple[str, str]:
    """Return (corrected_text, provider_name). Raises AllProvidersFailed."""
    langs = ", ".join(LANG_NAMES.get(l, l) for l in cfg.get("languages", ["ru", "uk", "en"]))
    system = SYSTEM_PROMPT.format(langs=langs)
    timeout = float(cfg.get("timeout_sec", 5))
    deadline = time.monotonic() + float(cfg.get("total_timeout_sec", 12))
    errors = []

    for p in cfg.get("providers", []):
        name = p.get("name", p.get("model", "?"))
        if not p.get("enabled", True) or not key_is_set(p):
            continue
        if _cooldown.get(name, 0) > time.monotonic():
            errors.append(f"{name}: rate limited, skipped")
            continue
        left = deadline - time.monotonic()
        if left < 1:
            errors.append("total timeout")
            break
        try:
            resp = _client(p, min(timeout, left)).chat.completions.create(
                model=p["model"],
                messages=[{"role": "system", "content": system},
                          {"role": "user", "content": text}],
                temperature=0,
                extra_body=p.get("extra_body") or None,
            )
            out = resp.choices[0].message.content or ""
            out = _clean(out, text)
            if not out:
                raise ValueError("empty answer")
            if len(out) > 2 * len(text) + 40:
                raise ValueError("answer much longer than the text (model chatted)")
            return out, name
        except Exception as e:  # noqa: BLE001 - any failure -> next provider
            status = getattr(e, "status_code", None)
            if status == 429:
                _cooldown[name] = time.monotonic() + 60
            msg = f"{name}: {type(e).__name__}" + (f" {status}" if status else "") + f" {str(e)[:150]}"
            log.warning(msg)
            errors.append(msg)

    if not errors:
        raise NoProviders("No AI provider configured: add an API key to config.json")
    raise AllProvidersFailed("; ".join(errors))
