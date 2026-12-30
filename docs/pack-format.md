# Scenery packs, version 1

A pack is a folder with changes to the landscape of one place. The [editor](editor.md) writes it, so this is only
needed to understand or check one.

| File | Content |
|---|---|
| `pack.json` | what it is, who made it, where it is |
| `changes.json` | the changes |
| `models/*.glb`, `pictures/*.png`, `.jpg`, `.webp` | own files |

Places are `[latitude, longitude]` in degrees, lengths are in metres. A pack does not belong to a route: everything
applies wherever a route comes past.

## pack.json

```json
{
  "format": 1,
  "id": "rheydt-hbf",
  "name": "Rheydt Hbf",
  "description": "The station and the square in front of it",
  "authors": ["Somebody"],
  "license": "CC-BY-SA-4.0",
  "area": [51.160, 6.435, 51.168, 6.446],
  "files": {
    "models/kiosk.glb": { "author": "Somebody", "source": "my own work", "license": "CC0-1.0" }
  }
}
```

- `id` is the name of the folder: small letters, digits and hyphens.
- `area` is south, west, north, east of everything in the pack.
- `license` is `CC-BY-SA-4.0`, `CC-BY-4.0` or `CC0-1.0`, for the pack and for each file.

## changes.json

```json
{
  "format": 1,
  "ground": [ {"tool":"raise","at":[51.1888,6.4410],"radius":20,"amount":3.7} ],
  "clear": [ {"what":"trees","at":[51.1890,6.4412],"radius":15} ],
  "objects": [
    {"kind":"bench","at":[51.1891,6.4415],"on":"rails","up":0.76,"turn":289.3},
    {"kind":"platform","points":[[51.1893,6.4417],[51.1888,6.4414]],"on":"rails","up":0.76,"width":4}
  ],
  "signals": { "osm:node/123": {"tags":{"main":"DE-ESO:ks"}} }
}
```

**ground** is a list of brush strokes, applied one after the other. `raise` adds `amount` in the middle and fades out,
`level` and `water` pull the ground to `amount` in metres above sea level, `smooth` evens it out, and `cover` sets what
grows there (`cover`: `meadow`, `field`, `broadleafForest`, ...).

**clear** removes what the map says in a circle: `trees`, `buildings`, `roads`, `platforms` (a whole piece at once) or
`walls`.

**objects** are things that were placed.

| Property | Meaning |
|---|---|
| `kind` | see below |
| `at` or `points` | the place, or the course of a line or corners of an area |
| `on` | what the height refers to: `ground` (usual) or `rails`, the height of the nearest track |
| `up` | metres above that |
| `turn` | degrees clockwise. At 0 the width runs from west to east and the front is to the south. For signals it is the direction of travel, 0 being north |
| `width`, `depth`, `height`, `roof`, `scale` | sizes; each kind has a usual value |
| `colour` | `#rrggbb` |
| `surface` | for roads and paved areas |
| `text` | on signs; the name of a signal |
| `file` | the model or picture |
| `tags` | for signals, as in [signals.md](signals.md) |

The kinds, with their usual sizes and limits, are in
[ObjectCatalog.cs](../geo/Weltgleis.Geo/Packs/ObjectCatalog.cs). Single things: `shelter`, `sign`, `bench`, `clock`, `lamp`, `bin`,
`machine`, `stairs`, `ramp`, `building`, `block`, `tree`, `conifer`, `bush`, `model`, `picture`, `signal`. Lines: `platform`,
`canopy`, `wall`, `fence`, `road`, `hedge`. Areas: `paving`. The game leaves out kinds it does not know.

**signals** corrects signals of the map, as described in [signals.md](signals.md#correcting-signals).

## Limits

10 MB for a file, 150 000 triangles for a model, 4096 pixels for the side of a picture, 40 MB and 60 km for a pack. A
model has to have everything inside, without references to other files.

`dotnet run --project tools/Weltgleis.Packs -- check <folder>` checks a pack. The game checks models and pictures again
before it opens them.

## How packs get to the players

1. The editor opens a pull request in [weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world), where
   `packs/<id>/` is one pack. A GitHub Action checks it, a person looks at it and merges it.
2. Another action runs `Weltgleis.Packs build`. It makes an archive `<id>-<hash>.zip` of each pack and an `index.json` with
   name, area, size and hash of all, and uploads them to the release `packs`.
3. The game reads the index when it opens a route, after a download and in the "Scenery" menu. It compares the areas with
   the line on this computer and downloads the archives that fit and are new. An archive with another hash than the index says
   is thrown away.
4. A pack that is gone from the index disappears from the computers as well.

Releases are used instead of a web site because they need no set-up, have no limit on traffic and carry files up to 2 GB.
A release holds 1000 files, which is enough for about 450 packs with their predecessors.

Several packs in one place are applied in the order of their ids, own ones last. An own copy of a shared pack replaces it.
