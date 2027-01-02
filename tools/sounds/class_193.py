"""The motors of class 193, outside and as they are heard in the cab. Called by prepare.sh. Writes the sounds and prints the tracks for sounds.json.

The numbers of the first recording, and those of the cab, were chosen together with somebody who judged the result by ear. Do not change them
without listening again."""
import json
import sys

import numpy as np
from scipy import signal
from scipy.ndimage import gaussian_filter1d, median_filter, uniform_filter1d

from kit import RATE, band, colour, even, finish, knocks, load, write

FROM, TO = sys.argv[1], sys.argv[2]
STEP = 2400  # samples between two numbers of a track


def track(x, low, high, start, end, harmonics, steepest):
    """The pitch over time: the comb of harmonics that fits best, as a smooth path (Viterbi)."""
    x = x[int(start * RATE):int(end * RATE)]
    f, t, z = signal.stft(x, RATE, nperseg=8192, noverlap=8192 - STEP)
    size = np.log(np.abs(z) + 1e-9)
    size = np.clip(size - median_filter(size, (61, 1)), 0, 2.5)
    c = np.exp(np.arange(np.log(low), np.log(high), 0.004))
    score = np.zeros((len(c), size.shape[1]))
    for k in range(1, harmonics + 1):
        i = c * k / f[1]
        j = np.floor(i).astype(int)
        q = (i - j)[:, None]
        score += (size[j] * (1 - q) + size[j + 1] * q) / k ** 0.3
    best, back = score[:, 0].copy(), []
    for m in range(1, score.shape[1]):
        ways = np.stack([np.pad(best, steepest, constant_values=-1e9)[steepest + o:steepest + o + len(best)] - abs(o) * 0.15 for o in range(-steepest, steepest + 1)])
        i = ways.argmax(0)
        back.append(i - steepest)
        best = ways.max(0) + score[:, m]
    path = [int(best.argmax())]
    for b in back[::-1]:
        path.append(int(np.clip(path[-1] + b[path[-1]], 0, len(c) - 1)))
    return t + start, c[np.array(path[::-1])]


# ---- The cab. How much weaker each band is inside was measured in a cab ride with the same kind of locomotive (YouTube GhxyDGE6w2M, seconds
# 107 to 235 and 2280 to 2395). Only these numbers were taken from it, no sound.
MIDDLES = np.array([31, 45, 63, 90, 125, 180, 250, 355, 500, 710, 1000, 1400, 2000, 2800, 4000, 5600, 8000, 11000, 16000], float)


def bands(x):
    f, p = signal.welch(x, RATE, nperseg=16384)
    o = np.array([10 * np.log10(p[(f >= c / 1.19) & (f < c * 1.19)].sum() + 1e-20) for c in MIDDLES])
    return o - 10 * np.log10(p[(f > 200) & (f < 4000)].sum())


INSIDE = np.array(json.loads(open(__file__.replace("class_193.py", "class_193_cab.json")).read()))


def only_motor(x, keep):
    """Lowers what is not a line of the motor, softly, so that nothing warbles."""
    f, t, z = signal.stft(x, RATE, nperseg=4096, noverlap=3072)
    size = np.abs(z)
    floor = uniform_filter1d(median_filter(size, size=(41, 1)), 25, axis=1)
    g = np.clip((size / (floor + 1e-12) - 1.3) / 2.5, 0, 1)
    g = keep + (1 - keep) * g
    g = uniform_filter1d(uniform_filter1d(g, 5, axis=1), 3, axis=0)
    return signal.istft(z * g, RATE, nperseg=4096, noverlap=3072)[1][:len(x)]


def damping(x):
    d = np.clip(INSIDE - bands(x), -32, 5)
    d[MIDDLES < 300] = np.minimum(d[MIDDLES < 300], 0)
    return d


def equalise(x, d):
    f = np.r_[0, 20, MIDDLES, RATE / 2]
    g = np.r_[d[0], d[0], d, d[-1]]
    grid = np.linspace(0, RATE / 2, 4097)
    curve = gaussian_filter1d(np.interp(np.log(np.maximum(grid, 1)), np.log(np.maximum(f, 1)), g), 6)
    return signal.fftconvolve(x, signal.firwin2(4097, grid, 10 ** (curve / 20), fs=RATE), "same")


def room(x, seed, mix=0.30):
    """The short echo of a small room: the recording convolved with a decay."""
    n = int(0.22 * RATE)
    h = np.random.default_rng(seed).standard_normal(n) * np.exp(-np.arange(n) / RATE / 0.035)
    h[:int(0.0025 * RATE)] = 0
    h = signal.sosfilt(signal.butter(2, [150, 3000], "bp", fs=RATE, output="sos"), h)
    h /= np.sqrt((h ** 2).sum())
    return x + mix * signal.fftconvolve(x, h)[:len(x)]


def cab(prepared, raw, low, keep):
    d = damping(only_motor(band(raw, low), keep))
    y = equalise(only_motor(prepared, keep), d)
    return np.stack([room(y, 1), room(y, 2)], 1)


def make(name, recording, low, knocks_above, pitch, good, colour_from, part, cab_part, cab_low, keep):
    raw = load(FROM, recording)
    t, hertz = pitch(raw)
    hertz = gaussian_filter1d(hertz, 6)
    x = even(knocks(band(raw, low), knocks_above), 1.2)
    x = colour(x, np.interp(np.arange(len(x)) / RATE, t, hertz), good, colour_from)
    a, b = (int(s * RATE) for s in part)
    inside = cab(x, raw[int(cab_part[0] * RATE):int(cab_part[1] * RATE)], cab_low, keep)
    write(f"{TO}/sounds/{name}.wav", finish(x[a:b]))
    write(f"{TO}/sounds/{name}-cab.ogg", finish(inside[a:b]), 8)
    numbers = np.interp(np.arange(part[0], part[1], STEP / RATE), t, hertz)
    print(json.dumps({"step": STEP / RATE, "hertz": [round(float(h), 1) for h in numbers]}))
    return x


if __name__ == "__main__":
    # From a stand to 10 km/h. Faster than that the recording is read faster, see docs/sound.md.
    make("motor", "departure-193550-trainhunter._OCnB_OWg2E", 110, 300, lambda x: track(x, 180, 620, 2.5, 40, 8, 3),
         [(2.3, 37.5)], 130, (2, 38), (0.4, 20.2), 110, 0.45)
