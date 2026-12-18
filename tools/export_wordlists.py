"""Exports the en/ru/uk word-frequency lists from the `wordfreq` package into
compact gzip files that the C# app embeds (Retypo/Data/<lang>.tsv.gz).

Format: one "word<TAB>zipf*10" line per word, sorted by word (ordinal), so the
app can keep them in one buffer and binary-search them.
Run:  pip install wordfreq  &&  python tools/export_wordlists.py
"""
import gzip
import math
import os

from wordfreq import get_frequency_dict

MIN_ZIPF = float(os.environ.get("MIN_ZIPF", "1.5"))
OUT = os.path.join(os.path.dirname(__file__), "..", "Retypo", "Data")

os.makedirs(OUT, exist_ok=True)
for lang in ("en", "ru", "uk"):
    d = get_frequency_dict(lang, "large")
    rows = []
    for word, f in d.items():
        z = math.log10(f * 1e9)
        # BMP only, so Python's code-point order equals .NET's ordinal UTF-16 order.
        if z >= MIN_ZIPF and word.isprintable() and "\t" not in word and max(map(ord, word)) < 0xD800:
            rows.append((word, min(round(z * 10), 255)))
    rows.sort()
    path = os.path.join(OUT, f"{lang}.tsv.gz")
    with gzip.open(path, "wt", encoding="utf-8", compresslevel=9, newline="\n") as f:
        for w, z in rows:
            f.write(f"{w}\t{z}\n")
    print(lang, len(rows), "words", os.path.getsize(path) // 1024, "KB")
