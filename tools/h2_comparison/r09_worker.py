"""Compatibility entry point for R09 worker commands and imports."""
if __name__ == "__main__":
    from runner import main
    main()
else:
    import sys
    from training import r09_worker as implementation

    sys.modules[__name__] = implementation
