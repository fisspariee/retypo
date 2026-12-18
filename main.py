import sys

if __name__ == "__main__":
    if "--selftest" in sys.argv:
        # Checks the bundled word lists without starting the tray app.
        import os
        from fixit.config import app_dir
        from fixit.layout import fix_layout
        out = fix_layout("ghbdtn rfr ltkf / руддщ bro / ghbdsn ,hfnt")
        with open(os.path.join(app_dir(), "selftest.txt"), "w", encoding="utf-8") as f:
            f.write(out + "\n")
        sys.exit(0)
    from fixit.app import main
    main()
