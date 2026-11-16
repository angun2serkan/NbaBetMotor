"""Compatibility import for the archived training module."""
import sys

from training import models as implementation

sys.modules[__name__] = implementation
