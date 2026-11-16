"""Public CLI for all comparison runs and compatibility import for the daily trainer."""
if __name__ == "__main__":
    from runner import main
    main()
else:
    import sys
    from training import worker as implementation

    # The original module object also preserves existing verification/mocking hooks.
    sys.modules[__name__] = implementation
