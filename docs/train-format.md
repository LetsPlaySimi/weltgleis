# Vehicles to download, version 1

The vehicles that players can download live in [weltgleis-trains](https://github.com/LetsPlaySimi/weltgleis-trains).
A vehicle is a 3D model with textures. The text files beside it only say what a model cannot: what it is called, how heavy
and strong it is, and who made it.

```
vehicles/class-101/
  model.glb                    the 3D model with its textures inside
  vehicle.json                 name, kind, authors, licence
  physics.json                 mass, brakes, drive and measures, see vehicle-format.md
  cab.json, cab/               what the levers and screens in the cab do, see cab-format.md (can be left out)
  sounds.json, sounds/         how it sounds, see sound.md (can be left out)
  liveries/
    wb-traffic-red/
      livery.json              name, authors, licence
      left.png, right.png      made by the game
    another-one/
      livery.json
      textures/paint.png       takes the place of the texture of the material "paint"
      left.png, right.png
```

A livery without `textures/` shows the model as it is. A livery with textures replaces the colours of the materials that
its files are called after (`.png`, `.jpg` or `.webp`). So a new livery needs no 3D program, only a repainted picture.

## Making a model in Blender

1. **Size and place:** units are metres. The vehicle lies along the Y axis with its **front towards -Y** (what "front view" shows).
   The origin is in the middle of the vehicle, **Z = 0 is the top of the rails**. The length over buffers is that in `physics.json`.
2. **Bogies:** two empties or objects called `bogie_front` and `bogie_rear`, with everything that belongs to a bogie as their children.
   Their distance is `bogieSpacing` in `physics.json`. The game turns them in curves.
3. **Wheelsets:** objects in the bogies whose names begin with `axle`, such as `axle_1`. Their origin is in the middle of the axle, and
   the game rolls them. Without any of these names the whole model stays rigid, on simple bogies of the game.
4. **Materials:** Principled BSDF with pictures for base colour, normal, roughness and metallic. Call the one that liveries change
   `paint` or the like: small letters, digits, `-` and `_`. Glass can be transparent (alpha).
   A fine texture can repeat over a surface, with the baked shadows (occlusion) in the second UV map.
5. **Cab:** levers, buttons, gauges and screens can work, see [cab-format.md](cab-format.md). Without that the driver sits in a plain cab.
6. **Pantographs** are part of the body. The contact wire is 5.5 m above the rails.
7. **Export:** File > Export > glTF 2.0, format *glTF Binary (.glb)*, "+Y Up" on, compression (Draco) off.

At most 150 000 triangles, 4096 pixels for the side of a texture and 40 MB. Usually 20 000 to 60 000 triangles and textures of 2048 or
4096 pixels are enough, since the vehicle may be in the train ten times. The game makes simpler versions for the distance, compresses
the textures for the graphics card and shrinks them according to the settings; nobody has to do that by hand.
In the memory of the graphics card a texture of 4096 x 4096 pixels takes 11 MB, or 22 MB if it is a normal map or has transparency,
however small its file is.

## Trying it out

Put the folder of the vehicle into `my-vehicles/` in the [user folder](world.md#where-things-are-stored), or start the game
with `-- --vehicles <folder with vehicles>`. It appears first in the train builder, marked "yours", and takes the place of a
downloaded one with the same id.

The train builder also makes `left.png` and `right.png`, the pictures from the side, whenever the model or a texture is newer than they
are. `godot-mono --path game -- --vehicles <folder> --take-pictures` does only that.

`dotnet run --project tools/Weltgleis.Packs -- check-trains <folder>` finds what would keep a vehicle from being published, for example a
model in centimetres or without a second bogie.

## vehicle.json

```json
{
  "format": 1,
  "id": "class-101",
  "name": "Class 101",
  "description": "Electric locomotive for fast passenger trains, built from 1996",
  "kind": "locomotive",
  "authors": ["Somebody"],
  "license": "CC-BY-SA-4.0",
  "source": "https://example.org/the-original-model"
}
```

- `id` is the name of the folder: small letters, digits and hyphens. The same goes for liveries.
- `kind` is `locomotive`, `coach` or `wagon`. A driving trailer is a coach with `"cabs": "front"` in `physics.json`.
- `license` is `CC-BY-SA-4.0`, `CC-BY-4.0` or `CC0-1.0`.
- `source` says where the model is from if it is not your own work. It can be left out.

`livery.json` has `format`, `id`, `name`, `authors`, `license` and `source` in the same way. `language`, such as `"de"`, chooses the language of the
screens in the cab, see [cab-format.md](cab-format.md#languages). `wear` says how dirty it is, see [Dirt and wear](#dirt-and-wear).

## Dirt and wear

No vehicle has to be painted dirty. The game puts dirt and wear on every one of them: dust and rain streaks on the walls, brake dust and
oil on the frame and the bogies, soot on the roof, insects on the ends, a film and scratches on the windows, prints of shoes on the floor,
and grease on the buffers. How much there is and where is thrown anew for every vehicle whenever a train appears, and then stays, so that no
two look the same. **So paint models and liveries clean**: dirt in the textures would be there twice, and always in the same places.

`wear` in `livery.json` says how dirty vehicles in this livery are, from 0 (new and washed) to 1 (neglected for years):

```json
"wear": { "from": 0.3, "to": 1 }
```

Each time the game picks a state between the two. A locomotive for passenger trains may have 0 to 0.5, one for freight trains 0.3 to 1.
`wear` in `vehicle.json` holds for all liveries that do not say it themselves. Without either it is 0.1 to 0.6 for locomotives, 0.1 to 0.5
for coaches and 0.4 to 1 for wagons.

With *Realism* on High the sides of old vehicles are slightly uneven, as thin sheets between posts are after some decades. It starts at an age of
about 0.5. The age is as high as the wear unless `vehicle.json` says something else, for vehicles that are old but washed:

```json
"age": { "from": 0.6, "to": 0.9 },
"shell": "steel"
```

`shell` says what the sides are made of: `steel` (flat sheets, if left out), `ribbed` (steel with grooves, which hardly bends) or `aluminium`
(profiles, which only get a few dents). Only faces with the material `paint` shine and are uneven, so use that name for the outside.

The game finds out by itself where the walls, the roof and the floor of a model are (`VehicleForm.cs`). For that it only needs the right size
and place, and normals that point outwards. The faces of the buffers have to lie at the length that `physics.json` gives, 1.75 m apart and about
1.06 m above the rails. Transparent materials count as windows.

`-- --wear 0.8` starts the game with all vehicles in one state, to look at a new model, and `--age 0.8` with all of that age. Players can switch dirt and wear off in the settings.

## Signs

A vehicle can have signs on the outside that say where the train goes, such as "RE6 Westerland (Sylt)". The player writes the line, and maybe
another destination than the last station, below the train in the train builder. `-- --line RE6 --destination Husum` does the same for one start.

In the model, each sign is an object of its own in the body: `sign_front`, `sign_rear`, `sign_side` or another name that begins with `sign_`.
Copies with the number that Blender adds (`sign_side.001`) show the same. It is only the lit area without its frame, flat or gently bent,
at least 1 mm away from everything else. Its UV map covers the whole picture, 0 to 1 in both directions, upright and readable for somebody
who stands outside, on both sides of the vehicle. Give it a dark material of its own: that is what is seen while a sign is off.

`vehicle.json` says what is on them:

```json
"signs": [
  { "part": "sign_front", "size": [160, 20], "dots": true, "colour": "#ffb020",
    "texts": [
      { "at": [2, 16], "text": "{train.line}", "size": 16 },
      { "at": [44, 16], "text": "{train.destination}", "size": 16, "width": 114 }
    ] },
  { "part": "sign_side", "size": [512, 128], "background": "#10205a",
    "texts": [{ "at": [20, 80], "text": "{train.line}  {train.destination}", "size": 56, "width": 472 }] }
]
```

- `size` is in pixels, in the proportions of the part, at most 2048. With `"dots": true` every pixel is a light of its own, as on an LED sign.
  Then use as many as the real one has, at most 512.
- `texts` have `at` (on the line that the letters stand on), `text`, `size`, `align`, `colour` and `when` like those on the
  [screens in the cab](cab-format.md#screens), and can use the same variables and formulas. A text that is longer than `width` is made smaller until it fits.
  With `dots` a very long one is shown in parts, one after the other.
- `colour` (`#ffffff`) holds for all texts that have none of their own, `background` is `#000000` if left out.
- `sign_front` and `sign_rear` stay dark where another vehicle is coupled to that end.

## Vehicles without a model yet

As a stand-in, a vehicle may have no `model.glb`. Then every `livery.json` has a `paint`, and the game draws a box in these
colours: `body`, `roof`, `underframe`, `bands` (stripes with `from`, `to` in metres above the rails and `colour`), `text` and `textColour`.
With a model there is no `paint`.

## How vehicles get to the players

1. A pull request in weltgleis-trains is checked by a GitHub Action, and a person looks at it.
2. Another action runs `Weltgleis.Packs build-trains`. It makes an archive of each vehicle with its model (`<vehicle>-<hash>.zip`)
   and of each livery (`<vehicle>.<livery>-<hash>.zip`), and of the sounds of a vehicle (`<vehicle>_sounds-<hash>.zip`), puts the
   pictures from the left beside them, writes an `index.json`, and uploads all of it to the release `trains`.
3. "Train Downloads" in the main menu reads the index and shows everything in it with a picture. A livery is downloaded together with
   its vehicle, unless that is there already. Archives with another hash than in the index are thrown away.
4. Opening the page also updates what is on the computer, and deletes what is gone from the index.
