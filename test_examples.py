"""Test script: runs the examples through the local layout fix, and (with --ai)
through the full pipeline using the providers in config.json.

    python test_examples.py          # local layout fix only, no network
    python test_examples.py --ai     # also call the AI (needs API keys)
    python test_examples.py --providers   # ping every provider separately
"""
import sys
import time

from fixit import ai
from fixit.config import key_is_set, load_config
from fixit.layout import fix_layout

sys.stdout.reconfigure(encoding="utf-8")

# (input, expected after local layout fix, rough expected after AI)
EXAMPLES = [
    ("ghbdtn rfr ltkf", "привет как дела", "Привет, как дела?"),
    ("ну я хз че делать завтра пойдем гулять", "ну я хз че делать завтра пойдем гулять",
     "Ну я хз, че делать. Завтра пойдем гулять?"),
    ("руддщ bro", "hello bro", "hello bro"),
    ("ghbdsn ,hfnt", "привіт брате", "Привіт, брате"),
    ("короче я вчера смотрел new episode и там такой plot twist", None,
     "Короче, я вчера смотрел new episode, и там такой plot twist."),
    ("Z pfdnhf gjqle d rbyj c lhepmzvb", "Я завтра пойду в кино с друзьями", None),
    ("ш ырщгдв пщ ещ еру ыещку", "i should go to the store", "I should go to the store."),
    ("vjq rjvgm.nth ckjvfkcz", "мой компьютер сломался", None),
    ("я сегодня нге успел поесть потомучто работал", None,
     "Я сегодня не успел поесть, потому что работал."),
    ("ldfq pfdnhf ctujlyz yt vjue", None, "Давай завтра, сегодня не могу."),
    ("це п'ять хвилин, xtrfq", None, None),
    ("plan b is ok, see you at 5", "plan b is ok, see you at 5", None),
]


def run_local():
    ok = bad = 0
    print("=== Local layout fix ===")
    for src, exp, _ in EXAMPLES:
        got = fix_layout(src)
        if exp is None:
            mark = "  "
        elif got == exp:
            mark, ok = "OK", ok + 1
        else:
            mark, bad = "XX", bad + 1
        print(f"[{mark}] {src!r}\n      -> {got!r}" + (f"   (expected {exp!r})" if mark == "XX" else ""))
    print(f"\nlocal: {ok} passed, {bad} failed")
    return bad == 0


def run_ai():
    cfg = load_config()
    print("\n=== Full pipeline (local + AI) ===")
    for src, _, exp in EXAMPLES:
        t = time.monotonic()
        try:
            out, prov = ai.correct(fix_layout(src), cfg)
        except ai.AllProvidersFailed as e:
            out, prov = f"<FAILED: {e}>", "-"
        print(f"{src!r}\n   -> {out!r}  [{prov}, {time.monotonic() - t:.1f}s]"
              + (f"\n      (roughly expected {exp!r})" if exp else ""))


def ping_providers():
    cfg = load_config()
    print("\n=== Providers one by one ===")
    for p in cfg["providers"]:
        if not key_is_set(p):
            print(f"- {p['name']}: no key")
            continue
        one = dict(cfg, providers=[dict(p, enabled=True)], total_timeout_sec=30, timeout_sec=30)
        t = time.monotonic()
        try:
            out, _ = ai.correct("ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb", one)
            print(f"- {p['name']} ({p['model']}): OK {time.monotonic() - t:.1f}s -> {out!r}")
        except ai.AllProvidersFailed as e:
            print(f"- {p['name']} ({p['model']}): FAIL {e}")


if __name__ == "__main__":
    good = run_local()
    if "--providers" in sys.argv:
        ping_providers()
    if "--ai" in sys.argv:
        run_ai()
    sys.exit(0 if good else 1)
