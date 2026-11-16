"""Daily forecast packet; rows carry identities but no current-day targets."""
import zlib

import numpy as np

FORECAST_DTYPE = np.dtype([("game","<i8"), ("team","<i8"), ("player","<i8"), ("prediction","<f8")])


def pack(identities, predictions):
    data = np.empty(len(predictions), dtype=FORECAST_DTYPE)
    for col, values in zip(("game","team","player"), identities.T, strict=True):
        data[col] = values
    data["prediction"] = predictions
    return zlib.compress(data.tobytes(), level=1)


def unpack(payload):
    return np.frombuffer(zlib.decompress(payload), dtype=FORECAST_DTYPE)
