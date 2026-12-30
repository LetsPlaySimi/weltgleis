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
applied, with the direction in neutral or without the key. `loco.traction_lock` says which of these it is.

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
- Brake reservoirs never run empty, so repeated braking cannot exhaust the brake.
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
