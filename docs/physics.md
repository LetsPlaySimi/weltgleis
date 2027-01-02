# Train physics

This describes what `core/` simulates, where the numbers come from and what is still simplified.
All values are SI units; brake pressures are in bar (gauge).

Status of a value:
**sourced** = taken from a source listed below, **calibrated** = chosen so that a known case comes out,
**estimate** = a plausible guess that should be replaced by real data.

## The idea in short

Every 10 ms the simulation adds up the forces on the train and divides by its mass:

- **Motors** pull, **gravity** pulls uphill or downhill.
- **Brakes, rolling, air and curve resistance** can only work against movement.
- **Wheel and rail** can only transmit a limited force (adhesion). More than that makes wheels spin or slide.

A spinning wheelset also has to be accelerated, so each vehicle counts as slightly heavier than it is
(rotating mass factor).

## Traction

The drive is limited by the maximum tractive effort at low speed and by power above that
(`F = P / v`). The test locomotive (90 t, 6400 kW, 320 kN, 240 kN electric brake, 200 km/h) follows typical
data of modern four-axle multi-system locomotives. The force builds up at 80 kN/s (estimate).

The test diesel (83 t, 300 kN, four engines with 2252 kW together, 160 km/h, wheels and dimensions) follows a German
passenger locomotive that also runs on the line to Sylt [5]. At the wheel it has 1900 kW: 84 % of the engine power,
an estimate for generator, motors and auxiliaries. Its electric brake (150 kN, 1500 kW), force ramp, resistance and
braked weights are estimates too; the last two are those of the electric locomotive scaled with the mass.

All vehicles with a drive in a train follow the same lever, each within its own limits and only where it has power. The
driver sits in the first vehicle, which may be a driving trailer without motors.

There is no traction without an overhead line (except for the diesel), with the parking brake or the train brake
applied, with the direction in neutral, without the key, with the main switch off, or while a door is released or not
closed. `loco.traction_lock` says which of these it is.

## Adhesion

| Value | Formula | Status |
| --- | --- | --- |
| Dry rail | `µ = 0.161 + 7.5 / (v + 44)`, v in km/h (Curtius and Kniffler, 1944) | sourced [1] |
| Modern locomotive | 1.65 × that | calibrated: needed so that 320 kN can be held up to 72 km/h |
| Wet / leaves | × 0.7 / × 0.35 | estimate |
| Sand | × 1.5, at most dry | estimate |
| Slip or slide protection | holds 95 % of the limit | estimate |
| Spinning or locked wheels | transmit 70 % of the limit | estimate |

## Resistance

- **Running resistance** `F = A + B v + C v²`. The coefficients in `content/vehicles/` are estimates.
- **Gradient** `F = m g × gradient`.
- **Curves** (Röckl): `650 / (r − 55)` ‰ from 300 m radius, `500 / (r − 30)` ‰ below [1][2].
  The lecture slides [1] give inconsistent radius limits; the split used here is the common one.
- **Rotating mass factor**: locomotive 1.2, coach 1.05, freight wagon 1.04, within the ranges in [1].

## Air brake

The driver's valve sets the pressure in the brake pipe (5 bar = released). Lowering it applies the brakes.

| Value | Used | Status |
| --- | --- | --- |
| Pipe drop for first application / full service | 0.4 / 1.5 bar | common values, not verified here |
| Maximum brake cylinder pressure | 3.8 bar | sourced [3] |
| Filling time to 95 %, P and R / G | 4 s / 24 s | within 3–5 s / 18–30 s [3] |
| Release time, P and R / G | 17.5 s / 52 s | within 15–20 s / 45–60 s [3] |
| Signal speed along the pipe | 250 m/s | estimate |
| Refill rate of the pipe, slower for long trains | — | estimate |

Each vehicle has a **braked weight** per brake position (G, P, R). The retarding force at full cylinder
pressure is 0.78 N per kilogram of braked weight. This is calibrated so that a vehicle braked to 80 % stops
from 120 km/h in about 1000 m [4].

## Compressed air

The main reservoirs of all powered vehicles count as one, joined along the train. Their compressors start together at the lower
pressure and stop at the upper one. They need the overhead line and the main switch like the motors; a diesel always has power.

| Value | Used | Status |
| --- | --- | --- |
| Compressors start / stop | 8.5 / 10 bar | 10 bar is the most allowed in the class 101 [6]. The main reservoir pipe has 8 to 10 bar [7]; 8.5 is a common value within that, not verified |
| Main reservoir | 800 l for each powered vehicle | sourced: 2 × 400 l in the class 101 [6], 1 × 800 l in the classes 111, 152 and 1216 [7] |
| Compressor | 2400 l/min | estimate. 1050 l/min in the class 423, up to 5600 l/min for screw compressors [7] |
| Compressor until at full speed | 1.5 s | estimate |
| Brake pipe | 0.8 l for each metre | 32 mm inside, a common value, not verified |
| A full brake application | 25 l for each vehicle | sourced: 13 to 33 l for a freight wagon [7] |
| Doors of one side of a vehicle, each movement | 20 l | estimate: two cylinders of 50 mm with a stroke of 0.8 m at 6 bar. Many newer doors are electric and use none |
| Horn, low / high | 1042.3 / 278 l/min at 8 bar, silent below 5 bar | sourced [8] |

Amounts of air are in litres at the pressure of the atmosphere, so `p × V` of the pressure above it. The brake pipe cannot be filled to
more than the main reservoirs have. Somebody who drives as usual does not notice: a test holds on and releases the brakes of 39 wagons
again and again and compares the pipe with one that has endless air.

## Doors, main switch and wipers

- There is **no traction until all doors are closed and locked**, as regulation (EU) 1302/2014, 4.2.5.5.7, asks for [9]. Releasing them is enough to lose it.
- Doors can be released up to 3 km/h (estimate for "at a standstill"). Above that the release falls back and they close.
- Passengers open released doors 0.3 to 2.3 s later (estimate), everywhere in the train. The driver can also open them all.
- A door opens in 2.5 s and closes in 3 s, both ± 0.5 s for an electric sliding plug door of a metro [10]. For other vehicles this is an estimate.
- With the **main switch** off, the motors neither pull nor brake at once, and the air brake takes over. Vehicles with their own engine do not have one.
- A **wipe** takes 2.5 s slowly and 1.79 s fast, and begins every 7.65 s with pauses: measured in recordings from two cabs, see [sound.md](sound.md).

## Electric brake and other brakes

- The electric brake is limited by force and power and fades out below 1.5 m/s (estimate).
- It **replaces** the air brake of its locomotive as far as it can (blending).
- The direct brake acts on the leading vehicle only; the parking brake holds with a fixed force.
- There is no traction while the brake pipe is below 4.5 bar or the parking brake is applied (estimate).

## Height of the track

The terrain model gives the height of the ground, not of the rails. It is noisy, it has holes where roads pass
under the line, and on bridges it shows the valley. The height of the rails is therefore the curve that stays
close to the ground while bending as little as possible (a Whittaker smoother over the whole track network, so
that tracks agree at switches):

- Ups and downs shorter than about 300 m are removed.
- Points more than 0.3 m off the curve count less, the further off the less (iteratively reweighted).
- Bridges and tunnels, and 30 m on both sides, are ignored.

Outside the detailed models only heights 30 m apart are known, and they include trees, roofs and the slopes beside the
line. There, ups and downs shorter than 2 km are removed, points more than 1 m off count less, and points above the
curve count a tenth. These values were fitted so that the track comes closest to the detailed one on both test lines;
see [world.md](world.md#heights) for what remains.

The values were chosen on the lines Mönchengladbach – Rheydt and along the middle Rhine by looking at the
resulting profiles; they are not an engineering standard. On the first line the steepest gradient over 100 m is
about 9 ‰. Real gradient tables are not freely available, so there is nothing to compare with exactly.

## How it is checked

The tests in `tests/Weltgleis.Core.Tests/Simulation/` compare against:

- the energy balance for acceleration at constant power,
- the UIC filling and release times,
- the reference stop from 120 km/h [4],
- the Mindener formula `s = 3.85 v² / (6.1 (1 + λ/10))` (λ = brake percentage, v in km/h) within 15 %.
  This formula is quoted from memory and was **not** checked against a primary source.

There is **no published reference** here for the acceleration time of a whole train; that test only
guards against gross errors. Comparing with real measurements (timetables, videos with a speedometer,
vehicle data sheets) is still open.

## Simplifications

- The AFB (speed control) is a simple controller with lever and electric brake only; its gains are estimates.
- Track gradient and curvature change abruptly; buffer stops just halt the train.
- Curve radius comes from the smoothed map geometry and is approximate.
- The train is rigid: no play or springs in the couplers.
- Several locomotives share the lever perfectly: no delay on the way to the rear one, no limit on the current they draw together.
- The brake reservoirs of the vehicles never run empty, so repeated braking cannot exhaust the brake. What they use is taken from the main reservoirs at once.
- No air leaks, and sand, pantographs, springs and toilets use none. There is no auxiliary compressor: the main switch can always be closed.
- The main switch stays on when the overhead line ends.
- No two-stage high-speed braking in position R, no magnetic track brake, no load-dependent braking.
- Motors do not overheat; tunnels do not add air resistance.

## Sources

1. M. Karatas, *Grundlagen der Schienenfahrzeugtechnik*, chapter 2, TU Darmstadt lecture:
   <https://www.etit.tu-darmstadt.de/media/eas/eas_lehre/lv/gds/02_Zugfoerderung.pdf>
2. Forum post on curve resistance (weak source):
   <https://www.stummiforum.de/t71333f2-Bogenwiderstand-von-Fahrzeugen.html>
3. UIC leaflets 540 and 543, known here only through secondary summaries, e.g.
   <https://www.scribd.com/document/723230276/UIC-543-Brake-Regulations-Governing-the-Equipment-of-Trailing-Stock>
4. <https://de.wikipedia.org/wiki/Bremsgewicht>
5. <https://de.wikipedia.org/wiki/Bombardier_Traxx>, section on the class 245
6. DB, *Baureihe 101*, data sheet for fire brigades, November 2008:
   <https://www1.deutschebahn.com/resource/blob/12718476/c7d3c9623e81800290d1c5630b06060e/DB-101_________11-2008-data.pdf>
7. M. Kache, *Bremsen der Schienenfahrzeuge (Grundlagen)*, TU Dresden lecture, 2020:
   <https://bildungsportal.sachsen.de/opal/oer/13Vvr3tqzJ0WQ>
8. Zöllner Signal, *Makrofon*, data sheet, the 370 and 660 Hz horns after EN 15153-2:
   <https://railway-news.com/wp-content/uploads/2022/07/Zollner-Makrofon-Signal-Horn.pdf>
9. <https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:02014R1302-20250427>, known here only through a summary of the clause
10. Lecture on metro doors (weak source):
   <https://www.slideshare.net/slideshow/rs10-level01-door-system-in-mass-rapid-transit-syytempptx/266499587>
