# Realism

One setting, five steps, on top of any [level](models.md#settings). It works like a pack of shaders that is laid over the game: *Off* is
the game as it is without it, to the last pixel, for computers that cannot do more. Every step has all that the steps below it have.

This page is the plan for everything that makes the world look more real. Nothing of that kind is added beside it.

| Step | Adds | State |
|------|------|-------|
| Light | a strong sun, dark blue shade, full colours | done |
| Medium | shiny paint, fine shade in corners, relief, sleepers and stones throw shadows | done |
| High | ballast with depth, blades of grass up to 45 m, ground with humps and patches, houses with depth, uneven metal on old vehicles | done |
| Extreme | grass up to 70 m, reflections, soft shadows, rays of light | done |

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
- **Grass** (`GrassField.cs`, `grass.gdshader`): tufts of 22 blades, made in the background in squares of 25 m around the camera, and between them weeds with
  leaves and flowers. Further away the blades are single triangles, fewer and broader. Each has the
  colour of the ground below, so that the meadow goes on where the blades end. None grows on the track, on roads and in houses
  (`Planting.HasGrass`).
- **Ground** (`WILD` in `terrain.gdshader`, `Planting.Hump`): scans of turf, soil and fallen leaves that push through each other, whichever
  stands higher, and humps of up to 30 cm that end 7 m from a track. `wild_ground` in `weathering.gdshaderinc` says what grows at a place, for the
  ground and for the blades on it. Each field has a crop of its own, with rows and the tracks of the tractor; the shares are estimates
  for summer. Banks are overgrown.
- **Trees** become [pictures](models.md) after 105 m instead of 230 m. The pictures were taken of the finest tree and look better than a tree
  of few large leaves; a simple model still throws the shadow.
- **Houses** (`DEEP_WINDOWS` in `built.gdshader`, `HouseFittings.cs`): windows lie 16 cm in the wall and have a room behind them, which exists
  only in the shader (interior mapping). Chimneys, gutters, dormers, parapets and balconies are real faces up to 600 m.
- **Old metal** (`UNEVEN` in `wear.gdshaderinc`, `SheetMetal.cs`): only the light is bent, not the outline. See
  [train-format.md](train-format.md#dirt-and-wear). It is shown three times stronger than it is, because paint here mirrors no trees and edges.

## Costs

RTX 2060, 2560 x 1440, all other settings at their highest, route Mönchengladbach to Düsseldorf at 160 km/h from km 3, whole picture in
milliseconds. Different places cost more or less.

| | Cab | Outside |
|---|-----|--------|
| Extreme, first version | 50 | 56 |
| Extreme now | 22 | 21 |
| Extreme now, 77 % resolution | 18 | 17 |
| Extreme now, 67 % resolution | 17 | 16 |

What made it slow, so that it does not come back:

- **Shadows** with an edge whose width the engine works out at every place (`LightAngularDistance`): 9 ms. A fixed soft edge looks almost the same.
- **The mirror of the water** draws the world a second time: 7 ms, even for a brook of a few pixels or a river behind a bank. Now it has to be in
  sight and fill 0.6 % of the picture (`WaterMirror`).
- **Edges** smoothed 8 times cost 5 to 10 ms more than 4 times.
- **Triangles** smaller than a pixel: loose stones, far blades of grass, leaves of trees beyond 100 m.

`ResolutionKeeper` does the rest: with the resolution on "Automatic" the world is drawn with fewer pixels when the graphics card cannot keep
60 pictures per second. The landscape is made in tiles around the camera and thrown away behind it (`TerrainView`), so a long route needs no more
memory than a short one.

## Ideas

- A reflection probe at the train, so that paint mirrors trees and platforms.
- Weeds between the rails of sidings, and hedges and fences between gardens.
