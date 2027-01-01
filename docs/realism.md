# Realism

One setting, five steps, on top of any [level](models.md#settings). It works like a pack of shaders that is laid over the game: *Off* is
the game as it is without it, to the last pixel, for computers that cannot do more. Every step has all that the steps below it have.

This page is the plan for everything that makes the world look more real. Nothing of that kind is added beside it.

| Step | Adds | State |
|------|------|-------|
| Light | a strong sun, dark blue shade, full colours | done |
| Medium | shiny paint, fine shade in corners, relief, sleepers and stones throw shadows | done |
| High | ballast with depth, blades of grass up to 45 m, ground with humps and patches, houses with depth, uneven metal on old vehicles | done |
| Extreme | grass up to 90 m, reflections, soft shadows, rays of light | done |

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

## Medium

- **Paint** (`SHINY` in `vehicle.gdshaderinc`): smoother and with a stronger reflection, until dirt covers it. What it mirrors is the sky, and
  below the horizon a plain ground (`ground` in `sky.gdshader`), because the photographs go on there with haze.
- **Shadows** of sleepers and loose stones, up to the distance at which the models change to simpler ones.
- Relief, gloss, light through leaves and fine shade are the [newer effects](models.md#settings), which this step switches on.

## High

- **Ballast** (`DEEP_BALLAST` in `ballast.gdshader`): parallax occlusion mapping up to 16 m. The eye goes on into the bed until it meets a
  stone, and from there towards the sun. How deep a place is comes from the brightness of the texture, where gaps are dark. On top lie more
  than twice as many real stones as usual.
- **Grass** (`GrassField.cs`, `grass.gdshader`): tufts of 13 blades, made in the background in squares of 25 m around the camera. Each has the
  colour of the ground below, so that the meadow goes on where the blades end. None grows on the track, on roads and in houses
  (`Planting.HasGrass`).
- **Ground** (`WILD` in `terrain.gdshader`, `Planting.Hump`): lush and dry places, bare earth, and humps of up to 30 cm that end 7 m from a track.
- **Houses** (`DEEP_WINDOWS` in `built.gdshader`, `HouseFittings.cs`): windows lie 16 cm in the wall and have a room behind them, which exists
  only in the shader (interior mapping). Chimneys, gutters, dormers, parapets and balconies are real faces up to 600 m.
- **Old metal** (`UNEVEN` in `wear.gdshaderinc`, `SheetMetal.cs`): only the light is bent, not the outline. See
  [train-format.md](train-format.md#dirt-and-wear). It is shown three times stronger than it is, because paint here mirrors no trees and edges.

## Costs

Milliseconds of the graphics card for each picture, RTX 2060, 1920 x 1080, level High, route Mönchengladbach to Düsseldorf from the cab at
200 km/h. Different places cost more or less.

| Off | Medium | High | Extreme |
|-----|--------|------|---------|
| 10 | 13 | 14.5 | 21 |

## Ideas

- A reflection probe at the train, so that paint mirrors trees and platforms.
- Weeds between the rails of sidings, and hedges and fences between gardens.
