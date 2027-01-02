"""What both scripts need: reading recordings and working on them. Everything is at 48 kHz."""
import subprocess
import sys
from pathlib import Path

import numpy as np
from scipy import signal
from scipy.io import wavfile
from scipy.ndimage import gaussian_filter1d, median_filter, minimum_filter1d

RATE = 48000
LEVEL = 0.1  # RMS of everything that goes on for long: -20 dB below full scale


def load(folder, name, channels=1):
    """A recording as numbers from -1 to 1: one row, or one column for each channel."""
    found = [f for f in Path(folder).rglob(name + ".*") if f.suffix in (".wav", ".ogg", ".mp3", ".webm", ".flac", ".m4a")]
    if not found:
        sys.exit(f"{name} is missing below {folder}")
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(found[0]), "-vn", "-ac", str(channels), "-ar", str(RATE), "-f", "f32le", "-"],
                         check=True, capture_output=True).stdout
    x = np.frombuffer(raw, np.float32).astype(float)
    return x if channels == 1 else x.reshape(-1, channels)


def cut(x, parts, fade=0.05):
    """Parts of a recording, from and to in seconds, joined with a short fade."""
    n = int(fade * RATE)
    out = np.zeros((0,) + x.shape[1:])
    for a, b in parts:
        y = x[int(a * RATE):int(b * RATE)].copy()
        if len(out):
            up = np.sin(np.linspace(0, np.pi / 2, n)).reshape((n,) + (1,) * (x.ndim - 1))
            out[-n:] = out[-n:] * up[::-1] + y[:n] * up
            y = y[n:]
        out = np.concatenate([out, y])
    return out


def band(x, low=None, high=None, order=4):
    if low:
        x = signal.sosfiltfilt(signal.butter(order, low, "hp", fs=RATE, output="sos"), x, axis=0)
    if high:
        x = signal.sosfiltfilt(signal.butter(order, high, "lp", fs=RATE, output="sos"), x, axis=0)
    return x


def less_noise(x, noise, most=0.1, begin=0, end=None):
    """Lowers what is not clearly louder than a part of the recording that has only the noise."""
    x = x[int(begin * RATE):None if end is None else int(end * RATE)]
    f, _, z = signal.stft(x, RATE, nperseg=1024, noverlap=768)
    usual = np.sqrt((np.abs(signal.stft(noise, RATE, nperseg=1024, noverlap=768)[2]) ** 2).mean(1, keepdims=True))
    gain = np.clip((np.abs(z) / usual - 1.8) / 2, most, 1)
    gain = gaussian_filter1d(gaussian_filter1d(gain, 2, axis=1), 1, axis=0)
    return signal.istft(z * gain, RATE, nperseg=1024, noverlap=768)[1][:len(x)]


def pitched(x, factor):
    """Read faster or slower, which makes it higher or lower."""
    n = int(len(x) / factor)
    return signal.resample(np.concatenate([x, np.zeros(RATE)]), int((len(x) + RATE) / factor))[:n]


def harmonics(x, pitch, count=14):
    """How loud each harmonic of a steady tone is, in dB of all of them together, and the exact pitch near the given one."""
    n = 1 << 18
    size = np.abs(np.fft.rfft(x * np.hanning(len(x)), n))
    near = lambda f, width: slice(int(f * (1 - width) * n / RATE), int(f * (1 + width) * n / RATE) + 1)
    steps = np.arange(pitch * 0.97, pitch * 1.03, 0.1)
    pitch = steps[np.argmax([sum(np.log(size[int(round(k * f * n / RATE))] + 1e-9) for k in range(1, 9)) for f in steps])]
    level = np.array([20 * np.log10(size[near(k * pitch, 0.006)].max() + 1e-12) for k in range(1, count + 1)])
    return pitch, level - 10 * np.log10((10 ** (level / 10)).sum())


def toned(x, pitch, change, between=0):
    """Makes each harmonic louder or quieter by some dB, and what lies between two of them by what lies between, less `between` dB."""
    n = len(x) + RATE
    f = np.fft.rfftfreq(n, 1 / RATE)
    gain = np.interp(f, pitch * np.arange(1, len(change) + 1), change)
    gain -= between * np.clip((np.abs((f / pitch + 0.5) % 1 - 0.5) * pitch - 8) / 25, 0, 1)
    return np.fft.irfft(np.fft.rfft(x, n) * 10 ** (gain / 20), n)[:len(x)]


def even(x, seconds):
    """Takes slow changes of the loudness out, such as coming nearer. The game sets the loudness."""
    hop = RATE // 100
    rms = np.sqrt((x[:len(x) // hop * hop].reshape(-1, hop) ** 2).mean(1) + 1e-12)
    level = gaussian_filter1d(np.log(rms), seconds * 100)
    return x * np.exp(-np.interp(np.arange(len(x)), np.arange(len(level)) * hop + hop / 2, level)) * 0.1


def knocks(x, above, most=2.2, span=61):
    """Lowers single knocks, which would give away that a place is heard again."""
    f, _, z = signal.stft(x, RATE, nperseg=1024, noverlap=768)
    size = np.abs(z)
    usual = median_filter(size, (1, span))
    gain = np.minimum(1, most * usual / (size + 1e-12))
    gain[f < above] = 1
    return signal.istft(z * gain, RATE, nperseg=1024, noverlap=768)[1][:len(x)]


def soft_knocks(x, most, edges=(300, 1200)):
    """Lowers what is louder than usual by more than `most` dB. Three bands by themselves, so that a deep knock does not hide a swish."""
    low = [band(x, high=f) for f in edges]
    hop, out = RATE // 200, 0
    for part in (low[0], low[1] - low[0], x - low[1]):
        rms = np.sqrt((part[:len(x) // hop * hop].reshape(-1, hop) ** 2).mean(1) + 1e-12)
        gain = gaussian_filter1d(minimum_filter1d(np.minimum(1, np.median(rms) * 10 ** (most / 20) / rms), 5), 1)
        out = out + part * np.interp(np.arange(len(x)), np.arange(len(gain)) * hop + hop / 2, gain)
    return out


def colour(x, pitch, good, low, smooth=0.45, width=0.10):
    """Gives one tone colour to one pitch: the level of each third of an octave becomes a smooth function of the pitch."""
    size, hop = 2048, 512
    f, t, z = signal.stft(x, RATE, nperseg=size, noverlap=size - hop)
    power = np.abs(z) ** 2
    edges = np.geomspace(low, 18000, 26)
    middles = np.sqrt(edges[1:] * edges[:-1])
    q = np.log(np.interp(t, np.arange(len(x)) / RATE, pitch))
    levels = np.stack([np.log(power[max(1, np.searchsorted(f, a) - 1):max(2, np.searchsorted(f, b) + 1)].mean(0) + 1e-14)
                       for a, b in zip(edges[:-1], edges[1:])])
    levels = gaussian_filter1d(levels, smooth * RATE / hop, axis=1)
    use = np.zeros(len(t), bool)
    for a, b in good:
        use |= (t > a) & (t < b)
    near = np.exp(-0.5 * ((q[:, None] - q[use][None]) / width) ** 2)
    near /= near.sum(1, keepdims=True)
    change = np.clip(levels[:, use] @ near.T - levels, -2.8, 2.8) * 0.5  # at most 12 dB
    spread = np.stack([np.interp(np.log(np.maximum(f, 1)), np.log(middles), change[:, i]) for i in range(change.shape[1])], 1)
    return signal.istft(z * np.exp(spread), RATE, nperseg=size, noverlap=size - hop)[1][:len(x)]


def lines(x, most=6.0):
    """Lowers tones that stand out by more than this many dB. In a noise that is heard for minutes they would hum."""
    f, _, z = signal.stft(x, RATE, nperseg=4096, noverlap=3072)
    usual = np.log(np.sqrt((np.abs(z) ** 2).mean(1)) + 1e-9)
    around = median_filter(usual, 61)
    gain = np.exp(-np.maximum(0, usual - around - most / 8.686))
    return signal.istft(z * gain[:, None], RATE, nperseg=4096, noverlap=3072)[1][:len(x)]


def less_ringing(x, most=5.0):
    """Lowers the tones of one particular rail, which would otherwise be heard at every switch of the world."""
    for _ in range(12):
        f, power = signal.welch(x, RATE, nperseg=4096)
        level = 10 * np.log10(power + 1e-15)
        over = (level - median_filter(level, 61)) * ((f > 200) & (f < 9000))
        at = over.argmax()
        if over[at] <= most:
            break
        # A bell filter, https://www.w3.org/TR/audio-eq-cookbook/
        gain, w = 10 ** ((most - 1 - over[at]) / 40), 2 * np.pi * f[at] / RATE
        alpha = np.sin(w) / (2 * f[at] / max(90, f[at] * 0.035))
        x = signal.lfilter([1 + alpha * gain, -2 * np.cos(w), 1 - alpha * gain], [1 + alpha / gain, -2 * np.cos(w), 1 - alpha / gain], x)
    return x


def noise_bed(x, low, high, seconds=0.25):
    """A noise that stays the same from beginning to end, for rolling, air and the like."""
    x = band(x, low, high)
    x = lines(knocks(x, low, most=1.8, span=121))
    x = even(x, seconds)
    return even(colour(x, np.ones(len(x)), [(0, len(x) / RATE)], low, smooth=seconds), seconds)


def finish(x, level=LEVEL, peak=0.89):
    """The same loudness for all, without clipping."""
    x = x * level / np.sqrt((x ** 2).mean())
    over = np.abs(x).max() / peak
    return x / over if over > 1 else x


def blows(x, search, after, length, count, low=400, high=9000, loud=8, quiet=None, tail=0.06, tone=None):
    """Single blows of wheels with quiet time behind them, each of them `length` seconds long, one after the other."""
    y = signal.sosfiltfilt(signal.butter(4, [low, high], "band", fs=RATE, output="sos"), x)
    hop = RATE // 500
    rms = 10 * np.log10(np.array([(y[i:i + 4 * hop] ** 2).mean() for i in range(0, len(y) - 5 * hop, hop)]) + 1e-12)
    ground = np.array([np.percentile(rms[max(0, i - 150):i + 150], 30) for i in range(len(rms))])
    at, about = signal.find_peaks(rms - ground, height=loud, distance=20, prominence=loud - 1)
    t = at * hop / RATE
    found = []
    for i in range(len(t) - 1):
        if not any(a < t[i] < b for a, b in search) or t[i + 1] - t[i] < after:
            continue
        a, n = int((t[i] - 0.006) * RATE), int(length * RATE)
        s = x[a:a + n].copy()
        if len(s) < n:
            continue
        if tone:  # a motor or a horn sounds in it
            level = 10 * np.log10(np.abs(np.fft.rfft(s * np.hanning(n))) ** 2 + 1e-12)[int(200 * length):int(4000 * length)]
            if np.percentile(level - median_filter(level, 61), 99) > tone:
                continue
        s[:144] *= np.linspace(0, 1, 144)
        s *= np.exp(-np.maximum(0, np.arange(n) / RATE - 0.06) / tail)
        s[-960:] *= np.linspace(1, 0, 960)
        found.append((about["peak_heights"][i], s / np.sqrt((s[:int(0.06 * RATE)] ** 2).mean())))
    # The clearest ones.
    found.sort(key=lambda p: -p[0])
    print(f"  {len(found)} blows found, {min(count, len(found))} used")
    return np.concatenate([s for _, s in found[:count]])


def write(path, x, quality=None):
    """As WAV with 16 bits, or as OGG Vorbis of this quality."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    data = np.round(np.clip(x, -1, 1) * 32767).astype("<i2")
    if quality is None:
        wavfile.write(path, RATE, data)
    else:
        channels = 1 if x.ndim == 1 else x.shape[1]
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(RATE), "-ac", str(channels), "-i", "-", "-c:a", "libvorbis", "-q:a", str(quality),
                        "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact", str(path)], input=data.tobytes(), check=True)
    rms = 20 * np.log10(np.sqrt((x ** 2).mean()))
    print(f"{path.name:24} {len(x) / RATE:6.1f} s  {path.stat().st_size / 1e6:5.2f} MB  RMS {rms:5.1f} dB  peak {20 * np.log10(np.abs(x).max()):5.1f} dB")
