"""The sounds that all vehicles have in common. Called by prepare.sh. Seconds are those of the recordings."""
import sys

import numpy as np
from scipy import signal
from scipy.ndimage import gaussian_filter1d

from kit import LEVEL, RATE, band, blows, cut, even, finish, harmonics, less_noise, less_ringing, lines, load, noise_bed, pitched, soft_knocks, toned, write

FROM, TO = sys.argv[1], sys.argv[2]


def bed(name, parts, low, high, to, quality=8, seconds=0.25):
    write(f"{TO}/{to}.ogg", finish(noise_bed(cut(load(FROM, name), parts), low, high, seconds)), quality)


# Rolling: trains that pass close by, at four speeds.
bed("passby_close-freight_romania", [(17, 62)], 60, 16000, "rolling-slow")
bed("passby_freight_koeln-west", [(48, 62.3)], 60, 16000, "rolling-medium")
bed("passby_trains-bitterfeld", [(23.5, 31), (11.8, 17.3)], 60, 16000, "rolling-fast")
bed("passby_trains-bitterfeld", [(67.8, 76.8)], 60, 16000, "rolling-very-fast")
bed("bridge_steel_netherlands", [(6.8, 15.6)], 80, 5000, "bridge")

# Curves and brakes. A squeal lives from its tones, so only its loudness is evened out.
squeal = band(load(FROM, "track_squeal_forest"), 900, 12000)
write(f"{TO}/squeal-curve.ogg", finish(cut(squeal, [(0.1, 9), (30.6, 39.5), (11, 14)])), 8)
stop = band(load(FROM, "brake_stop-from-inside_croatia"), 900, 15000)
write(f"{TO}/squeal-stop.ogg", finish(cut(stop, [(7.3, 15.9)])), 8)
stop = band(load(FROM, "brake_freight-stop_krakow"), 900, 15000)
write(f"{TO}/squeal-stop-blocks.ogg", finish(cut(stop, [(6, 16.8)])), 8)
bed("brake_freight_plombieres", [(34, 46)], 300, 14000, "brake-blocks")
bed("brake_freight-stop_krakow", [(21.5, 24.7), (25.6, 60)], 700, 16000, "air")
air = band(load(FROM, "brake_air-release"), 200)
n = int(1.2 * RATE)
air = air[:3 * RATE] * np.concatenate([np.ones(3 * RATE - n), np.linspace(1, 0, n) ** 2])
write(f"{TO}/air-release.wav", finish(air))

# Blows of single wheels, one after the other in one file.
joint = band(load(FROM, "track_joint-freight-90kmh_australia"), 90)
write(f"{TO}/hit-joint.wav", finish(blows(joint, [(7.5, 24)], 0.19, 0.3, 24), 0.08))
switch = band(load(FROM, "track_junction_netherlands"), 90)
write(f"{TO}/hit-switch.wav", finish(less_ringing(blows(switch, [(3.5, 22)], 0.13, 0.3, 16)), 0.08))
inside = band(load(FROM, "cab_am62-mons-nimy_belgium"), 40)
write(f"{TO}/hit-cab.wav", finish(less_ringing(blows(inside, [(20, 176)], 0.2, 0.35, 20, 60, 1500, 7, tail=0.09, tone=10)), 0.08))

# Inside: real rumble from a cab, and the air and the wheels as they are heard in a coach.
rumble = load(FROM, "cab_am66-verviers_belgium", 2)
rumble = np.stack([noise_bed(cut(rumble[:, c], [(140, 200)]), 28, 260, 0.5) for c in (0, 1)], 1)
write(f"{TO}/cab-rumble.ogg", finish(rumble), 6)
coach = load(FROM, "coach_ride-modrice_czech", 2)
coach = signal.sosfiltfilt(signal.tf2sos(*signal.iirnotch(4550, 30, RATE)), coach, axis=0)  # a faint whistle that comes and goes
coach = np.stack([noise_bed(cut(coach[:, c], [(185.5, 221.5)]), 250, 8000) for c in (0, 1)], 1)
write(f"{TO}/cab-air.ogg", finish(coach), 7)

# Surroundings: the phrases of a nightingale one by one, each in 5.5 s, and how quiet it is between them.
night = load(FROM, "station_sbahn-buch-nightingale", 2)
def quieter_noise(x, most=0.2):
    """Lowers what is always there by up to 14 dB and leaves alone what stands out, here the bird."""
    f, _, z = signal.stft(x, RATE, nperseg=1024, noverlap=768)
    size = np.abs(z)
    usual = np.median(size, 1, keepdims=True)
    gain = np.clip((size / usual - 1.5) / 2.5, most, 1)
    gain = gaussian_filter1d(gaussian_filter1d(gain, 1.5, axis=1), 1, axis=0)
    return signal.istft(z * gain, RATE, nperseg=1024, noverlap=768)[1][:len(x)]


song = band(night[int(5 * RATE):int(65 * RATE)], 1250)
birds = np.zeros_like(night)
birds[int(5 * RATE):int(65 * RATE)] = np.stack([quieter_noise(song[:, c]) for c in (0, 1)], 1)
n = int(5.5 * RATE)
edge = np.minimum(1, np.minimum(np.arange(n), np.arange(n)[::-1]) / (0.35 * RATE))[:, None]
phrases = []
for a, b in [(10.0, 12.9), (16.9, 18.9), (22.3, 26.3), (31.3, 32.8), (42.2, 47.2), (53.5, 56.1), (59.1, 61.9)]:
    middle = int((a + b) / 2 * RATE) - n // 2
    inside = np.clip((np.abs(np.arange(n) / RATE - 2.75) - (b - a) / 2) / 0.5, 0, 1)[:, None]  # only the phrase, not its neighbours
    phrase = birds[middle:middle + n] * edge * np.cos(inside * np.pi / 2) ** 2
    phrases.append(phrase / np.sqrt((phrase ** 2).mean()) ** 0.6)  # those of a bird further away are not much quieter
write(f"{TO}/birds.ogg", finish(np.concatenate(phrases), 0.05), 7)
parts = [(26.8, 29.4), (39.3, 41.9), (50.9, 53.2), (56.5, 58.9)]
quiet = np.stack([noise_bed(cut(night[:, c], parts, 0.3), 120, 9000, 0.4) for c in (0, 1)], 1)
write(f"{TO}/quiet.ogg", finish(quiet), 6)

# ---- Equipment


def edges(x, start=0.003, end=0.1):
    """Fades in and out, in seconds."""
    x = x.copy()
    a, b = int(start * RATE), int(end * RATE)
    x[:a] *= np.linspace(0, 1, a)
    x[-b:] *= np.linspace(1, 0, b) ** 2
    return x


def horn(name, a, b, recorded, pitch, to, like=None, less=0):
    """From the first sound to where it is let go. Behind its beginning it stays equally loud. What lies between the harmonics gets quieter by
    `less` dB: the train that the horn belongs to."""
    x = band(load(FROM, name), 250, 9000)[int(a * RATE):int(b * RATE)]
    flat = even(x, 0.1)
    n, m = RATE // 4, RATE // 10
    x = x / np.sqrt((x[n:n + m] ** 2).mean()) * np.sqrt((flat[n:n + m] ** 2).mean())
    u = np.clip((np.arange(len(x)) - n) / m, 0, 1)
    x = pitched(x * (1 - u) + flat * u, pitch / recorded)
    if like:
        own, level = harmonics(x[int(0.4 * RATE):], pitch, len(like))
        change = np.clip(np.array(like) - level, -18, 18)
        raw, clean = toned(x, own, change), toned(x, own, change, less)
        clean = even(clean, 0.04)
        clean *= np.sqrt((raw[n:n + m] ** 2).mean() / (clean[n:n + m] ** 2).mean())
        # Only once the pitch is steady, or the harmonics would be taken for what lies between them.
        u = np.clip((np.arange(len(x)) / RATE - 0.05) / 0.15, 0, 1)
        x = raw * (1 - u) + clean * u
    write(f"{TO}/{to}.wav", finish(edges(x, end=0.01), 0.2))


# How loud the harmonics of both tones of a class 185 are, in dB of all together, measured with harmonics.py. Nothing of that recording is
# used (docs/sound.md). Its high tone is 1.690 times the low one.
LOW = [-8, -1, -14, -27, -20, -26, -25, -25, -26, -40, -29, -36, -36, -38]
HIGH = [0, -13, -22, -31, -21, -33, -36, -41, -37, -42, -43, -45, -44, -41]
horn("horn_train-and-passby_leipzig", 5.01, 7.22, 380, 380, "horn-low", LOW, 20)
horn("horn_class-628", 0.3, 2.33, 622, 380 * 1.690, "horn-high", HIGH, 12)
horn("horn_class-628", 4.5, 5.95, 597, 380 * 1.690, "horn-high-cab")  # recorded inside

# Doors: the clap is where the door of the game arrives, after 2.5 s when it opens and after 3 s when it closes.
door = band(load(FROM, "door_open_netherlands"), 80)
door = cut(less_noise(door, door[int(6.4 * RATE):int(7.6 * RATE)]), [(1.4, 2.35), (3.75, 5.9)])
write(f"{TO}/door-opens.wav", finish(edges(door, 0.01, 0.2)))
door = band(load(FROM, "door_mix-3"), 150)
door = less_noise(door, door[int(59 * RATE):int(60 * RATE)])[int(54.85 * RATE):int(58.6 * RATE)]
write(f"{TO}/door-closes.wav", finish(edges(door, 0.05, 0.4)))

# Two breakers of buildings, for the one on the roof and the relays in the cab.
for name, parts in (("switch_breaker-big", [(0.17, 0.75, "main-switch-on"), (1.57, 2.6, "main-switch-off")]),
                    ("switch_contactor-siemens", [(2.41, 2.8, "cab-switch-on"), (3.42, 3.9, "cab-switch-off")])):
    x = band(load(FROM, name), 60)
    for a, b, to in parts:
        write(f"{TO}/{to}.wav", finish(edges(x[int(a * RATE):int(b * RATE)], end=0.15), 0.06))

# The air compressor of a tilting train from beside it: how it starts, how it runs, and how it stops and lets go of its air. All equally loud.
pump = band(load(FROM, "air_compressor_tilting-train"), 60, 14000)
run = lines(pump[int(3.4 * RATE):int(30.6 * RATE)], 14)
loud = LEVEL / np.sqrt((run ** 2).mean())
write(f"{TO}/compressor.ogg", run * loud, 7)
write(f"{TO}/compressor-starts.wav", edges(soft_knocks(pump[int(1.84 * RATE):int(4.0 * RATE)], 5), end=0.7) * loud)
write(f"{TO}/compressor-stops.wav", edges(pump[int(30.5 * RATE):int(35.0 * RATE)], 0.2, 2.5) * loud)

# The wiper of a parked car without its motor, heard from inside. Nothing is taken out, only the knocks at both ends are softer. With pauses
# between the wipes it is read 13 % slower, for a bigger wiper; without pauses it is as fast as in the recording.
car = band(load(FROM, "wiper_parked-car"), 90, 6000)
wipe = lambda at, length, factor, start, end: edges(pitched(soft_knocks(car[int(at * RATE):int((at + length) * RATE)], 8), factor), start, end)
slow = [wipe(78.92 + 5.26 * i, 1.914, 0.87, 0.08, 0.25) for i in range(6)]
fast = [wipe(24.93 + 1.815 * i, 1.85, 1, 0.03, 0.05) for i in range(8)]
write(f"{TO}/wiper-slow.ogg", finish(np.concatenate(slow), 0.03), 7)
write(f"{TO}/wiper-fast.ogg", finish(np.concatenate(fast), 0.03), 7)
