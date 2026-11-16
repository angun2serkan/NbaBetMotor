"""Compatibility import for the archived training module."""
import sys

from training import r09_features as implementation

sys.modules[__name__] = implementation
