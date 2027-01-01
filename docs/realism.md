# Realism

One setting, five steps, on top of any [level](models.md#settings). It works like a pack of shaders that is laid over the game: *Off* is
the game as it is without it, to the last pixel, for computers that cannot do more. Every step has all that the steps below it have.

This page is the plan for everything that makes the world look more real. Nothing of that kind is added beside it.

| Step | Adds | State |
|------|------|-------|
| Light | a strong sun, dark blue shade, full colours | done |
| Medium | sleepers and stones throw shadows, paint that shines | planned |
| High | ballast with depth, uneven metal on old vehicles, houses with depth | planned |
| Extreme | grass beside the line | planned |

## Rules

- `Realism` in `GraphicsSettings` (core) is the only switch. What a step means is asked there by name, such as `HasStrongLight`; no other
  code compares steps.
- In a shader a part is switched on with a `#define`, as for the newer effects, so that *Off* compiles to what it was before.
- A change is done when pictures with `--realism off` are the same as before, pixel by pixel (`--still`), and the cost is measured.
- No technique that smears over time (TAA, FSR 2, SDFGI): the displays in the cab have to stay sharp at 230 km/h.

## Light

The photographed sky contains the sun, a few pixels that are thousands of times brighter than the rest. The engine lights the world with the
whole picture, and then the sun of the game comes on top. So the sun shone twice, once of it from all sides and without shadow: shade was about
three times too bright, and grey. `sky.gdshader` limits the picture where it lights the world. What one sees of the sky stays the same. With the
shade dark, the sun can be stronger and the contrast of the tone curve (AgX) higher. All numbers are in `Daylight.cs` and were chosen by eye.
