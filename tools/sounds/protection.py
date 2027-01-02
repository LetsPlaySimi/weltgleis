"""The warning tones of the train protection. Called by prepare.sh. Seconds are those of the recordings."""
import sys

import numpy as np

from kit import RATE, band, even, finish, load, write

FROM, TO = sys.argv[1], sys.argv[2]


def join(x, parts, fade=0.03, wave=1 / 300):
    """Parts of the same tone, each begun where its waves fit those before."""
    n = int(fade * RATE)
    up = np.sin(np.linspace(0, np.pi / 2, n)) ** 2
    out = x[int(parts[0][0] * RATE):int(parts[0][1] * RATE)].copy()
    for a, b in parts[1:]:
        a = int(a * RATE)
        a += max(range(int(wave * RATE)), key=lambda d: np.corrcoef(out[-n:], x[a + d:a + d + n])[0, 1])
        y = x[a:int(b * RATE)].copy()
        y *= np.sqrt((out[-4 * n:] ** 2).mean() / (y[:4 * n] ** 2).mean())
        out = np.concatenate([out[:-n], out[-n:] * (1 - up) + y[:n] * up, y[n:]])
    return out


# The horn of a real PZB, while the driver of a Talent acknowledges a distant signal at caution.
horn = band(load(FROM, "yt_l9ZwWYSdO3Q"), 300, 9000)
write(f"{TO}/pzb-horn.wav", finish(horn[int(1158.72 * RATE):int(1160.74 * RATE)], 0.12))

# The buzzer of the dead man's circuit of a Belgian multiple unit, four times. In the place of a Sifa.
buzzer = band(load(FROM, "cab_am66-verviers_belgium"), 380, 15000)
write(f"{TO}/vigilance-buzzer.wav", finish(even(join(buzzer, [(191.04, 191.52), (85.08, 85.47), (29.40, 29.78), (137.72, 138.1)]), 0.1), 0.12))
