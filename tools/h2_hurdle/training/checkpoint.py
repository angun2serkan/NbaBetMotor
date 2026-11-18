"""Forecast-only daily packets. Current outcomes are never encoded."""
import zlib
import numpy as np

DTYPE = np.dtype([("game","<i8"),("team","<i8"),("player","<i8"),
                  ("prediction","<f8"),("probability","<f8"),("positive_mean","<f8")])


def pack(identities,prediction,probability,positive_mean):
    values = np.empty(len(prediction),dtype=DTYPE)
    for i,key in enumerate(("game","team","player")):
        values[key] = identities[:,i]
    values["prediction"],values["probability"],values["positive_mean"] = prediction,probability,positive_mean
    return zlib.compress(values.tobytes(),level=1)


def unpack(payload):
    return np.frombuffer(zlib.decompress(payload),dtype=DTYPE)
