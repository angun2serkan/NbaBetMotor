"""Compatibility import for the archived training module."""
import sys

from training import features as implementation

sys.modules[__name__] = implementation
