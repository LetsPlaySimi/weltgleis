# Train protection

Off by default. "Settings" in the main menu, "Driving", chooses Off, Sifa, or Sifa and PZB, from the next drive on. Only a train whose
first vehicle has a cab at the front has it.

| | Key | Gamepad | Variable |
|-|-|-|-|
| Sifa: awake | 1 | press the left stick | `cab.sifa.pedal` |
| Wachsam: seen a signal that announces a stop or a low speed | 2 | press the right stick | `cab.pzb.acknowledge` |
| Frei: release from a limit, and after a forced braking | 3 | Start | `cab.pzb.release` |
| Befehl: held down to pass a signal at stop | 4 | | `cab.pzb.override` |

Tablets have buttons for them. Cabs can connect their own controls and lamps, see [api.md](api.md) for all variables. The game shows the
lamps and the speed that is allowed now. While an answer is urgent, its lamp gets a red frame; while the train is too fast or brakes, the
allowed speed does. What the buttons are for is in the help (H) and in the pause menu.

## How it is built

The core only knows `ITrainProtection` (`core/Weltgleis.Core/Protection`): lamps, controls, a horn, a notice, and whether it brakes. What is
German is in `protection/Weltgleis.Protection.Germany`, without Godot. Another country would be another project like it, and
`Drive.cs` picks it. It moves with the steps of the simulation, 10 ms.

- `Sifa.cs` and `Pzb.cs` know nothing but time, distance, speed and buttons.
- `Magnets.cs` says where the track magnets lie.
- `GermanProtection.cs` connects them with the train and the signals.

## Sifa

| | | |
|-|-|-|
| Lamp | after 30 s without a sign of life | UIC 641 [5] |
| Tone | 2.5 s later | UIC 641 [5], [6] |
| Forced braking | another 2.5 s later | UIC 641 [5], [6] |
| Works | above 3 km/h | [6] |
| Lets go | with the pedal, and the power lever at zero | [6] |

A real driver holds the pedal down and lets go of it for a moment. To spare the finger, a press counts as that moment. So letting go
for more than 2.5 s, which a real Sifa notices too, does not exist here.

## PZB 90

The type comes from the braked weight percentage of the train, [1] and [4]: 111 and more O, 66 to 110 M, below U. Brake position G is always U.

| | O | M | U |
|-|-|-|-|
| Top limit, or 5 km/h above what the train may run if that is less | 165 km/h | 125 | 105 |
| 1000 Hz: limit, reached this long after the magnet | 85 km/h, 23 s | 70, 29 s | 55, 38 s |
| 500 Hz: limit at the magnet and 153 m later | 65 to 45 km/h | 50 to 35 | 40 to 25 |
| 500 Hz, restrictive | 45 to 25 km/h | 25 | 25 |

- **1000 Hz**, at a signal that announces a stop or a low speed: *Wachsam* within 4 s. Newer vehicles allow 2.5 s [7]. The limit stays for
  2.5 s, then falls evenly, and holds for 1250 m. *Frei* works from 700 m on, when the yellow lamp goes out.
- **500 Hz**, shortly before a signal at stop: 250 m long, without *Frei*. Who pressed *Frei* too early is stopped here.
- **2000 Hz**, at a signal at stop: forced braking, unless *Befehl* is pressed. Then at most 45 km/h.
- **Restrictive**: slower than 10 km/h for 15 s, 45 km/h is the limit until the end, or 25 after a 500 Hz magnet. Two blue lamps take
  turns. After a 500 Hz magnet of type O the speed for that is 30 km/h, falling to 10.
- **Start of a journey**: 45 km/h for 550 m, *Frei* ends it.
- **Forced braking** ends with *Frei* below 30 km/h. Who is let go while rolling must still stop within 15 s, or it brakes again.
- The horn sounds while the PZB brakes, as an answer while *Wachsam* or *Befehl* is pressed, when *Frei* worked, and for a second at the
  end of a restrictive 500 Hz limit.

`tests/Weltgleis.Core.Tests/Protection` drives along these curves.

## Where the magnets lie: an estimate

The map does not have them, so `Magnets.cs` follows the rules for signals in [2]:

- 1000 Hz at every distant signal that announces a stop or at most 60 km/h. Boards (Ne 2) that stand alone are always on. Repeaters have none.
- 2000 Hz at every main signal at stop.
- 500 Hz 260 m before entry, exit and intermediate signals at stop or with at most 30 km/h, but not before block signals, and not if
  another main signal stands in between. 260 m is the usual distance today, it was 250 m until 2018 [7]. Real lines have them where the way
  behind the signal is short, and sometimes elsewhere.

Also estimates: the shortest forced braking of 3 s, one flash per second, and that 5 km/h above the top limit brake at once.

## What is missing

Magnets at speed boards (Lf 6), speed checks between signals, level crossings and shunting signals; lines without PZB; switches that cut
the devices out; the spoken words and the rattle (Schnarre) of some makes, for which the horn sounds; LZB and ETCS. A railwayman has not
checked any of this.

## Sources

Only numbers and rules are taken from them, all read on 2027-01-02.

1. DB InfraGO, Ril 483.0101, valid from 2025-12-14: <https://www.dbinfrago.com/resource/blob/13699416/29bfb307653ead442549c7f0c88f2ef6/Ril-483-0101-INB-2027-data.pdf>
2. Its annex 1, magnets: <https://www.dbinfrago.com/resource/blob/13699418/d28bbc8496df3bc9141e28b4eb304bf9/Ril-483-0101A01-INB-2027-data.pdf>
3. Its annex 2, lamps: <https://www.dbinfrago.com/resource/blob/13699420/3d59f82072ff73aa4202fbbeec46f9a2/Ril-483-0101A02-INB-2027-data.pdf>
4. Its annex 4, types: <https://www.dbinfrago.com/resource/blob/13699424/4bfc83ce61f964a695e6fb116ac5b6d3/Ril-483-0101A04-INB-2027-data.pdf>
5. UIC 641, as quoted in a thesis of HAW Hamburg: <https://reposit.haw-hamburg.de/bitstream/20.500.12738/17823/1/BA_Sicherheitsnachweis%20eines%20bahntechnischen%20SIL3-Systems.pdf>
6. <https://de.wikipedia.org/wiki/Sicherheitsfahrschaltung>
7. <https://de.wikipedia.org/wiki/Punktförmige_Zugbeeinflussung>
