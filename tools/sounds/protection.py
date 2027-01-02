"""The warning tones of the train protection. Called by prepare.sh. Seconds are those of the recordings."""
import sys

import numpy as np
from scipy import signal
from scipy.interpolate import CubicSpline
from scipy.ndimage import gaussian_filter1d

from kit import RATE, band, finish, load, write

FROM, TO = sys.argv[1], sys.argv[2]
WAVE = 112  # samples of one wave of the buzzer: 428.6 Hz, 0.05 % below the recording


def straight(x, pitch, wave):
    """Reads a tone so that each of its waves is exactly `wave` samples long."""
    t = np.arange(len(x)) / RATE
    low = signal.butter(2, 25, fs=RATE, output="sos")
    turns, sizes = 0, 0
    for k in (1, 2, 3):
        line = signal.sosfiltfilt(low, x * np.exp(-2j * np.pi * pitch * k * t))
        size = np.abs(line).mean()
        turns, sizes = turns + size * np.unwrap(np.angle(line)) / k, sizes + size
    waves = pitch * t + gaussian_filter1d(turns / sizes / 2 / np.pi, 0.02 * RATE, mode="nearest")
    at = np.interp(np.arange(np.ceil(waves[0] * wave) + 1, np.floor(waves[-1] * wave) - 1) / wave, waves, np.arange(len(x)))
    return CubicSpline(np.arange(len(x)), x)(at)


def held(x, pitch, wave, seconds, noise, seed=3):
    """Holds a short steady tone. Its waves become one, the mean of all of them, so that nothing in it comes back in time with the
    joints. What differs from the mean is the noise of the recording, which is laid under it in pieces."""
    y = straight(x, pitch, wave)
    y = y[:len(y) // wave * wave].reshape(-1, wave)[8:-8]
    loud = gaussian_filter1d(np.sqrt((y ** 2).mean(1)), 4, mode="nearest")[:, None]
    y = y / loud * loud.mean()
    mean = y.mean(0)
    rest = (y - mean).ravel()
    out = np.tile(mean, int(seconds * RATE / wave))
    piece, fade = int(0.16 * RATE), int(0.05 * RATE)
    shape = np.ones(piece)
    shape[:fade] = np.sin(np.linspace(0, np.pi / 2, fade))
    shape[-fade:] = shape[:fade][::-1]
    dice = np.random.default_rng(seed)
    for at in range(0, len(out) - piece, piece - fade):
        a = dice.integers(0, len(rest) - piece)
        out[at:at + piece] += noise * dice.choice([-1, 1]) * rest[a:a + piece] * shape
    return out


# The horn of a real PZB, while the driver of a Talent acknowledges a distant signal at caution.
horn = band(load(FROM, "yt_l9ZwWYSdO3Q"), 300, 9000)
write(f"{TO}/pzb-horn.wav", finish(horn[int(1158.72 * RATE):int(1160.74 * RATE)], 0.12))

# The buzzer of the dead man's circuit of a Belgian multiple unit, in the place of a Sifa. It is heard four times for less than half a second, and
# differently each time. Joined, they wobbled. So this is only the longest one.
buzzer = band(load(FROM, "cab_am66-verviers_belgium"), 380, 15000)
write(f"{TO}/vigilance-buzzer.wav", finish(held(buzzer[int(191.04 * RATE):int(191.52 * RATE)], 428.8, WAVE, 9, 0.35), 0.12))
