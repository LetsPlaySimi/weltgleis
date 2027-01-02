"""The sounds that all vehicles have in common. Called by prepare.sh. Seconds are those of the recordings."""
import sys

import numpy as np

from kit import RATE, band, blows, cut, finish, load, noise_bed, write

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
write(f"{TO}/hit-switch.wav", finish(blows(switch, [(3.5, 22)], 0.13, 0.3, 16), 0.08))
inside = band(load(FROM, "cab_am62-mons-nimy_belgium"), 40)
write(f"{TO}/hit-cab.wav", finish(blows(inside, [(20, 176)], 0.2, 0.35, 20, 60, 1500, 7, tail=0.09), 0.08))

# Inside: real rumble from a cab, and the air and the wheels as they are heard in a coach.
rumble = load(FROM, "cab_am66-verviers_belgium", 2)
rumble = np.stack([noise_bed(cut(rumble[:, c], [(140, 200)]), 28, 260, 0.5) for c in (0, 1)], 1)
write(f"{TO}/cab-rumble.ogg", finish(rumble), 6)
coach = load(FROM, "coach_ride-modrice_czech", 2)
coach = np.stack([noise_bed(cut(coach[:, c], [(185.5, 221.5)]), 250, 8000) for c in (0, 1)], 1)
write(f"{TO}/cab-air.ogg", finish(coach), 7)

# Surroundings: a nightingale, without the city below it and without steps and voices.
birds = band(load(FROM, "station_sbahn-buch-nightingale", 2), 1100)
write(f"{TO}/birds.ogg", finish(cut(birds, [(6.8, 13.2), (16.3, 31.8), (36.2, 64.5)], 0.4), 0.05), 7)
