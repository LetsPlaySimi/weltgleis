# Sound

Everything you hear is a real recording with a free licence. Recordings are cut, filtered, evened out, read faster or slower and mixed.
Nothing is made by an oscillator or by generated noise. Authors and licences are in [CREDITS.md](../content/CREDITS.md) and, for
vehicles, in their `sounds.json`.

## How it works

1. `core/Weltgleis.Core/Sound` mixes everything. `TrainSound.Observe` is told once per frame how the train runs. Another thread calls
   `TrainSound.Render` and gets samples for a few **emitters**: the eight bogies nearest to the listener (four on a tablet), one for all
   bogies ahead of these and one for all behind, each of the first four vehicles with sounds of their own or a drive, the front of the train, the
   cab, and the surroundings.
   It makes no garbage while it plays.
2. `game/scripts/Sound/SoundView.cs` puts a loudspeaker at each emitter and keeps 0.1 s of sound ready, so a slow frame makes no gap.
3. `Volumes.cs` has the buses: Train (Outside and Inside), Surroundings and Interface. For somebody in the cab, Outside gets dull and
   16 dB quieter. In a tunnel it echoes. A limiter on the master keeps everything below -1 dB.

**No loops.** A recording that plays for long is taken apart into pieces of about a second (`RunPlayer`). It picks a place that fits, joins
it where the waves match, and avoids the last three pieces completely and older ones most of the time. A recording of a motor
comes with a *track*, its pitch at every moment. Then only places with nearly the right pitch are taken, and read so much faster or slower
that the pitch is exact.

**Wheels hit** joints, switches and crossings one wheelset after the other. Where that is follows from the track (`TrackKnocks`): at the
blades, and where the two tracks are 1.435 m apart. Joints in the rails are not in the map, so there is one at every main signal
(estimate). The time of each blow is calculated to the sample.

**Doppler** is only for a listener beside the track, and calculated in the core. Godot's own would hear a jump whenever the world is moved.

## sounds.json

The same format is used for what all vehicles share ([content/sounds/sounds.json](../content/sounds/sounds.json), files in
`game/assets/sounds`) and for one vehicle (`sounds.json` and the folder `sounds/` beside its `physics.json`). Comments are allowed.

```
{
  "format": 1,
  "files": {
    "motor.wav": { "author": "...", "source": "https://...", "license": "CC-BY-SA-4.0", "changes": "cut, mono" }
  },
  "layers": [
    { "name": "motors", "at": "vehicle",
      "runs": [{ "file": "motor.wav", "track": { "step": 0.05, "hertz": [200, 201, ...] } }],
      "pitch": { "input": "wheelSpeed", "points": [[0, 200], [9.9, 800]] },
      "volume": [{ "input": "effort", "points": [[0.01, -60], [1, 0]] }] }
  ]
}
```

A file is called like `motor-cab.ogg`: OGG Vorbis, or WAV with 16 bits. Licences are `CC0-1.0`, `CC-BY-...` and `CC-BY-SA-...` with 2.0, 2.5, 3.0 or
4.0, or without a number where the source names none. All sounds of a vehicle together have at most 20 MB.

A layer has **one** of these:

| | |
|-|-|
| `runs` | Goes on for as long as needed. Several recordings with `for` are faded into each other by `along` (an input); `stretch` lets them follow it in pitch. `use` names the good parts in seconds, `shortest`, `longest` and `fade` the pieces. With `start` it always begins with so many seconds from the beginning of the file, such as the first sound of a horn. |
| `hits` | Single blows, for every wheelset that passes what `on` names: `joint`, `blade`, `frog`, `crossing`. |
| `once` | One of these files, either `when` an input rises above a value (`{ "input", "above", "below" }`, or with `"falls": true` when it falls below the lower one), or `every` [shortest, longest] seconds by chance. |

And these as needed:

| | |
|-|-|
| `at` | `bogies`, `vehicle` and `front`, which is that of the train (one channel), `cab`, `warnings` and `surroundings` (two channels are possible) |
| `volume` | Curves from an input to dB. Several are added. -60 is silent. |
| `pitch` | A curve to Hz for recordings with a track, otherwise to a factor |
| `each` | Length of one blow in seconds, when a file has many of them one after the other |
| `vary` | How much higher or lower each `hits` and `once` may be by chance, usually 0.05 |
| `only` | `locomotive`, `coach`, `wagon`, and `powered` for all with a drive |
| `share` | The share of bogies that have the sound, such as 0.35 of them squealing |

Inputs: `speed` and `wheelSpeed` (m/s), `traction`, `electricBrake` and `effort`, the larger of both (share of the highest force), `cylinderPressure`
(bar), `brakeApplying`, `brakeReleasing` and `pipeVenting` (bar/s), `curvature` (1/m), `bridge`, `tunnel` and `daylight` (0 to 1), `vigilanceTone` and `protectionHorn` (0 or 1).
For the equipment: `hornLow`, `hornHigh`, `mainSwitch`, `doorsOpening`, `doorsClosing` (0 or 1), `compressor` (its speed, 0 to 1), `wiperSlow` and
`wiperFast` (1 on the way out, 0 on the way back).

A layer of a vehicle takes the place of a general one **with the same name**. So a vehicle gets its own horn with layers called `low horn`
and `low horn in the cab`.

## Adding a sound

1. Find a recording with a free licence on the page where its author published it. The "Public Domain Mark" is not a licence.
2. Cut it with a script in `tools/sounds`, so that others can do it again. Long sounds get -20 dB RMS; the volume belongs into `sounds.json`.
3. Write the file and the layer into `sounds.json`. For the game itself also add a line to `content/CREDITS.md`; a test compares them.
   New WAV files need `compress/mode=0` in their `.import`.
4. Check a vehicle with `dotnet run --project tools/Weltgleis.Packs -- check-trains <folder>`.

All files here were made with

    tools/sounds/prepare.sh RECORDINGS game
    tools/sounds/prepare.sh RECORDINGS protection
    tools/sounds/prepare.sh RECORDINGS class-193 ../weltgleis-trains/vehicles/class-193

where `RECORDINGS` is a folder with the originals.

To hear or measure a drive, let it run by itself and film it. Godot writes the sound into the same file:

    godot-mono --path game --fixed-fps 30 --write-movie drive.avi -- --route <id> \
      --program "0:view=cab;1:cab.combined_lever=1;60:cab.combined_lever=-0.5;100:quit"

`--no-sound` starts without any.

## The class 193

The recording is the start of 193 550, whose whine is a clean line from 200 to 540 Hz. How high it is at which speed was measured in
a cab ride of another class 193: 480 Hz at 6.4 km/h, 618 Hz at 14 km/h and 800 Hz from 35 km/h to about 45 km/h, where the
line disappears.

From there on the motors have another line, which begins at about 380 Hz and grows evenly with the speed: 8.2 Hz for each km/h. In three
accelerations of that ride it is always 1.27 times as high as the line of the gears, which is 600 Hz at 93 km/h. It is there when the locomotive pulls or brakes with its
motors, as loud as the first one up to about 66 km/h, and gets weaker after that, while the gears stay. In the game both are layers of their own
with the same recording (`motors above 45 km/h` and `gears`), so the sound of pulling does not stop when the first line does. Faster than 93 km/h
is an estimate. The motors fade more slowly than in the cab ride, where the driver also took back the power.

Above 540 Hz the recording is read faster, 1.5 times for the first line and 1.8 times for the motors at 120 km/h.

The cab version is the same recording, made duller by as much as the levels in the cab ride differ, with a short echo of a small room.

## Horn, doors, wipers, main switch and compressor

All vehicles share these. "Stand-in" means: a real recording, but of something else.

| Sound | What it is |
|-|-|
| Low horn | A train that whistles before Leipzig, 380 Hz. Inside it is the same one, quieter: a stand-in |
| High horn | The Makrofon of a class 628, 622 Hz, read 3 % faster to 642 Hz. In its cab it was recorded at 597 Hz and is read 8 % faster |
| Doors close | The driving trailer of an Intercity 2 with its warning tone of 1.9 kHz. The clap comes after 3 s, when the door of the simulation is closed |
| Doors open | Stand-in: a Dutch train. Its slide is shortened to 2.5 s. The tone of 2.8 kHz in other recordings of Dutch doors is not in it |
| Main switch | Stand-in: a breaker of a building on the roof, and a contactor in the cab |
| Compressor | The one of an Australian tilting train, from beside it: its real start, its even hum and its real stop, where it lets go of its air |
| Wipers | Stand-in: a car on dry glass, from inside. With pauses and slow it is read 13 % slower, for a bigger wiper; fast is as recorded |

No noise reduction is used for the wipers: the recording is quiet between the wipes. The cabs of locomotives that were found are not, and
what noise reduction left of them sounded bad.

Outside, both horns are filtered to sound like the two tones of one locomotive. The reference is a class 185 that sounds low at 7.2 s and high at
8.1 s (<https://www.youtube.com/watch?v=MRTMHKDa39Q>). It is not free, so it was only measured, with `tools/sounds/harmonics.py`, and nothing of it is
in the game. Its high tone is 1.690 times the low one, in the game it is 1.688 times. Its tones are 412 and 696 Hz while it comes nearer, which makes them
higher; the game stays at the 380 Hz of the free recording. Of other locomotives the ratio is 1.65 (class 218) to 1.80 (class 146). What is left:

| dB of all harmonics together | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | Noise |
|-|-|-|-|-|-|-|-|-|-|-|-|-|-|
| Low, class 185 | -8 | -1 | -14 | -27 | -20 | -26 | -25 | -25 | -26 | -40 | -29 | -36 | -17 |
| Low, game | -8 | -1 | -14 | -25 | -19 | -26 | -25 | -25 | -26 | -40 | -29 | -36 | -17 |
| High, class 185 | 0 | -13 | -22 | -31 | -21 | -33 | -36 | -41 | -37 | -42 | -43 | -45 | -17 |
| High, game | 0 | -12 | -23 | -32 | -21 | -32 | -36 | -41 | -38 | -41 | -43 | -48 | -22 |

These are means over the whole tone. In any 0.6 s single harmonics of the game are up to 8 dB louder, because they fluctuate in the recordings, as they do in
the reference (up to 16 dB between pieces of 0.2 s). The high tone of the reference follows directly on the low one and swells for 0.1 s; in the game it begins
at once. The high tone in the cab is not filtered, as there is no reference from inside.

How often a wiper moves is from two cab rides of that channel: every 7.65 s with pauses, each 2.5 s long (Moers), and without pauses every
1.79 s (<https://www.youtube.com/watch?v=gf07x0HCfLs>, Wunstorf to Lehrte).

## Sifa and PZB

`warnings` is the place for tones that the driver must not miss. They go past the train and the cab straight to the volume "Messages", and are
8 dB quieter from outside. Their names are `vigilance tone` and `protection horn`.

| | |
|-|-|
| PZB horn | The real one, 349 Hz, from a cab ride with a Talent. It sounds there after distant signals at caution, as often as the rules say |
| Sifa | **Stand-in**: the buzzer of the dead man's device in a Belgian AM66, 430 Hz. No free recording of a German one was found. It is heard for less than half a second at a time, so the waves of one tone are averaged and held, with the noise of the recording under them |

Neither was changed in pitch. They were chosen by measuring, and then listened to. At first the buzzer was joined from four tones. Their harmonics differ by up to
20 dB, so it wobbled as they came round. Now the harmonics stay the same as long as it sounds.

## Numbers

Measured with a class 193 and five coaches on an RTX 2060, in a debug build. "Level" is the RMS in a film at the usual volume, in dB below full scale.

| | |
|-|-|
| Work | 14 loudspeakers take 1.4 to 1.8 % of one processor core; 0 gaps in 110 s. With 13 it was 2.2 % in another drive; 0 gaps in 150 s, also at 8 frames per second |
| Frame rate, high graphics, without waiting for the screen | 103 with sound, 102 without, so no difference that can be measured |
| Files | 9.2 MB for the game, 4.3 MB for the class 193; about 60 MB in memory |
| Level outside, 18 m from the locomotive | pulling at 8 to 26 km/h -27 to -30, rolling at 56 km/h -35, at 120 km/h -24 |
| Level in the cab | pulling at 8 to 26 km/h -24 to -28, rolling at 56 km/h -33, at 120 km/h -25 |
| Horn, low / high | -19 / -20 outside, 14 m from the locomotive, -22 / -21 in the cab. Strongest tones 762 Hz, the second of 380 Hz, and 642 Hz |
| Doors, wiper | -28 when doors close, 20 m from the locomotive; -45 for the slow and -42 for the fast wiper in the cab, where it is otherwise -60 |
| Compressor | -32 outside, 14 m from the locomotive |
| Loudest sample | -4.9, where the limiter takes the tips off blows at switches |

Rolling gets 9 dB louder when the speed doubles. In the real cab ride, pulling is 7 to 12 dB(A) louder than rolling at 93 km/h; in the game it is 8 and 7 dB(A) louder than rolling at 95 and 120 km/h.
The blows of a joint in such a film come 0, 90, 280 and 370 ms after the first wheelset. For axles 3.0 m and bogies 9.5 m apart it should be 0, 89, 282 and 371 ms at 121 km/h.

## What is missing

A recording of a class 193 that pulls at more than 45 km/h, fans and the hum at a standstill, the motors of all other locomotives, diesel engines, a
real main switch of a locomotive, a wiper of a locomotive without noise, a low horn from the inside, a German Sifa, and the spoken words and the rattle of some PZB. The speeds of the rolling recordings are estimates, from the rhythm of the wagons. Bridges
all sound a little like steel, because the map does not say which are.
