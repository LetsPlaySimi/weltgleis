# Vehicles to download, version 1

The vehicles that players can download live in [weltgleis-trains](https://github.com/LetsPlaySimi/weltgleis-trains).
Every folder in `vehicles/` is one vehicle:

| File | Content |
|---|---|
| `vehicle.json` | what it is and who made it |
| `physics.json` | mass, brakes, drive and measures, see [vehicle-format.md](vehicle-format.md) |
| `liveries/<id>/livery.json` | one way it is painted; at least one |

There are no 3D models yet. The game draws vehicles from their measures and colours.

## vehicle.json

```json
{
  "format": 1,
  "id": "class-101",
  "name": "Class 101",
  "description": "Electric locomotive for fast passenger trains, built from 1996",
  "kind": "locomotive",
  "authors": ["Somebody"],
  "license": "CC-BY-SA-4.0"
}
```

- `id` is the name of the folder: small letters, digits and hyphens. The same goes for liveries.
- `kind` is `locomotive`, `coach` or `wagon`. A driving trailer is a coach with `"cabs": "front"` in `physics.json`.
- `license` is `CC-BY-SA-4.0`, `CC-BY-4.0` or `CC0-1.0`.

## livery.json

```json
{
  "format": 1,
  "id": "wb-intercity",
  "name": "WB Intercity",
  "authors": ["Somebody"],
  "license": "CC-BY-SA-4.0",
  "paint": {
    "body": "#dfe1e0",
    "roof": "#7d8387",
    "underframe": "#2b2d30",
    "bands": [ { "from": 1.65, "to": 2.05, "colour": "#c4161c" } ],
    "text": "WB",
    "textColour": "#c4161c"
  }
}
```

`bands` are stripes along the sides, `from` and `to` in metres above the rails; later ones cover earlier ones.
`underframe`, `bands`, `text` and `textColour` can be left out.

## How vehicles get to the players

1. A pull request in weltgleis-trains is checked by a GitHub Action
   (`dotnet run --project tools/Weltgleis.Packs -- check-trains <folder>`), and a person looks at it.
2. Another action runs `Weltgleis.Packs build-trains`. It makes an archive of each vehicle (`<vehicle>-<hash>.zip`) and of
   each livery (`<vehicle>.<livery>-<hash>.zip`) and an `index.json`, and uploads them to the release `trains`.
3. "Vehicles" in the main menu reads the index and shows everything in it with a picture. A livery is downloaded together with
   its vehicle, unless that is there already. Archives with another hash than in the index are thrown away.
4. Opening the page also updates what is on the computer, and deletes what is gone from the index.
