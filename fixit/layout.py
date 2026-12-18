"""Local keyboard-layout fixer for EN <-> RU / UA.

For every whitespace-separated chunk we try converting it as if it had been
typed in the wrong layout. If the converted word is a common word in the
target language (checked with the `wordfreq` frequency lists) and the original
is not, we replace it.
"""
from __future__ import annotations

import re
from functools import lru_cache

from wordfreq import zipf_frequency

# ---------------------------------------------------------------- key maps
# US QWERTY key  ->  character produced by the same key in the RU / UA layout.
_EN_LOWER = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`"
_RU_LOWER = "йцукенгшщзхъфывапролджэячсмитьбюё"
_UA_LOWER = "йцукенгшщзхїфівапролджєячсмитьбю'"

_EN_UPPER = 'QWERTYUIOP{}ASDFGHJKL:"ZXCVBNM<>~'
_RU_UPPER = "ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮЁ"
_UA_UPPER = "ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ'"

EN_TO_RU = dict(zip(_EN_LOWER + _EN_UPPER, _RU_LOWER + _RU_UPPER))
EN_TO_UA = dict(zip(_EN_LOWER + _EN_UPPER, _UA_LOWER + _UA_UPPER))
EN_TO_UA.update({"\\": "ґ", "|": "Ґ"})

# Reverse direction: only letters are mapped, so normal punctuation typed in
# the Cyrillic layout ("." "," "?" ...) is kept as is.
def _reverse_letters(m: dict) -> dict:
    return {v: k for k, v in m.items() if v.isalpha()}

RU_TO_EN = _reverse_letters(EN_TO_RU)
UA_TO_EN = _reverse_letters(EN_TO_UA)
CYR_TO_EN = {**RU_TO_EN, **UA_TO_EN}

_LATIN = re.compile(r"[A-Za-z]")
_CYR = re.compile(r"[А-Яа-яЁёІіЇїЄєҐґ]")
_TRAIL_PUNCT = re.compile(r"[.,!?;:]+$")
_CORE = re.compile(r"^[^\w']*(.*?)[^\w']*$", re.S)

# Tunables
MIN_SCORE = 2.0        # converted word must be at least this common (zipf scale 0..8)
MARGIN_LONG = 1.0      # and this much more common than the original
MARGIN_SHORT = 0.5     # short words (<=2 letters) only change with context
MAJORITY_BONUS = 0.5   # prefer the language most of the line was converted to


def _convert(text: str, table: dict) -> str:
    return "".join(table.get(ch, ch) for ch in text)


def _core(word: str) -> str:
    m = _CORE.match(word)
    return (m.group(1) if m else word).strip("'")


@lru_cache(maxsize=4096)
def _score(word: str, lang: str) -> float:
    core = _core(word).lower()
    if not core:
        return 0.0
    if lang == "en" and _CYR.search(core):
        return 0.0
    if lang in ("ru", "uk") and _LATIN.search(core):
        return 0.0
    return zipf_frequency(core, lang)


def _letters(word: str) -> int:
    return sum(ch.isalpha() for ch in _core(word))


def _candidates(chunk: str, langs: set[str]):
    """Yield (converted_text, target_lang) for a chunk."""
    has_lat = bool(_LATIN.search(chunk))
    has_cyr = bool(_CYR.search(chunk))
    if has_lat and not has_cyr:
        m = _TRAIL_PUNCT.search(chunk)
        variants = [chunk]
        if m:  # also try keeping the trailing punctuation as real punctuation
            variants.append(chunk[: m.start()])
        for v in variants:
            tail = chunk[len(v):]
            if "ru" in langs:
                yield _convert(v, EN_TO_RU) + tail, "ru"
            if "uk" in langs:
                yield _convert(v, EN_TO_UA) + tail, "uk"
    elif has_cyr and not has_lat and "en" in langs:
        yield _convert(chunk, CYR_TO_EN), "en"


def _orig_score(chunk: str, langs: set[str]) -> float:
    if _LATIN.search(chunk):
        return _score(chunk, "en") if "en" in langs else 0.0
    return max([_score(chunk, l) for l in ("ru", "uk") if l in langs] or [0.0])


def fix_layout(text: str, langs=("ru", "uk", "en")) -> str:
    """Return text with wrong-layout words converted."""
    langs = set(langs)
    parts = re.split(r"(\s+)", text)
    words = [(i, p) for i, p in enumerate(parts) if p and not p.isspace() and _letters(p)]
    if not words:
        return text

    # Pass 1: score every candidate.
    info = {}
    for i, w in words:
        cands = [(c, l, _score(c, l)) for c, l in _candidates(w, langs)]
        info[i] = (_orig_score(w, langs), cands)

    # Which language did confident (long-word) conversions go to?
    votes: dict[str, float] = {}
    votes_count = []
    for i, w in words:
        orig, cands = info[i]
        if _letters(w) >= 3 and cands:
            c, l, s = max(cands, key=lambda x: x[2])
            if s >= MIN_SCORE and s >= orig + MARGIN_LONG:
                votes[l] = votes.get(l, 0) + s
                votes_count.append(i)
    majority = max(votes, key=votes.get) if votes else None
    long_words = sum(1 for _, w in words if _letters(w) >= 3)
    converted_share = (sum(1 for _ in votes_count) / long_words) if long_words else 0

    # Pass 2: decide.
    out = list(parts)
    for i, w in words:
        orig, cands = info[i]
        if not cands:
            continue
        best = max(cands, key=lambda x: x[2] + (MAJORITY_BONUS if x[1] == majority else 0))
        c, l, s = best
        if _letters(w) >= 3:
            ok = s >= MIN_SCORE and s >= orig + MARGIN_LONG
            # Not a word either way (a typo typed in the wrong layout), but most of
            # the line was converted: convert it too, the AI step fixes the typo.
            if not ok and orig == 0 and majority and converted_share >= 0.5:
                maj = [x for x in cands if x[1] == majority]
                if maj:
                    c, l, s = maj[0]
                    ok = True
        else:
            # Short words like "z" (я), "b" (и), "rf" (ка) are ambiguous on their own;
            # change them only if the rest of the line went that way (or there is no rest).
            context_ok = (majority == l) or (long_words == 0)
            ok = context_ok and s >= MIN_SCORE and s >= orig + MARGIN_SHORT
        if ok:
            out[i] = c
    return "".join(out)


if __name__ == "__main__":
    import sys
    print(fix_layout(" ".join(sys.argv[1:])))
