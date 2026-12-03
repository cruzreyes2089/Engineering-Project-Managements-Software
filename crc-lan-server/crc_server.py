import sys
from crc.launcher import main


def run():
    try:
        main()
    except KeyboardInterrupt:
        pass
    except SystemExit as e:
        if e.code not in (None, 0):
            print("\n" + str(e.code)); _pause()
        raise
    except Exception as e:                      # never let the window vanish before the message can be read
        import traceback; traceback.print_exc()
        print("\nSomething went wrong (see above). Send a photo or screenshot of this window to your support contact."); _pause(); sys.exit(1)


def _pause():
    if getattr(sys, "frozen", False):           # only in the packaged program (double-clicked window)
        try: input("\nPress Enter to close this window...")
        except EOFError: pass


if __name__ == "__main__":
    run()
