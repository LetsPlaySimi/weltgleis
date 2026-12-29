# Route files and corrections

A route file in `content/routes/` holds a track network imported from OpenStreetMap. The game applies two
layers of corrections on top: `content/overrides/<route>.json` (shared by everyone) and
`overrides/<route>.json` in the game's user folder (only on your computer). Later layers win.

## Importing

1. Download the area from the Overpass API (south, west, north, east):

```sh
curl -o area.json -A weltgleis-import https://overpass-api.de/api/interpreter --data-urlencode \
  'data=[out:json][timeout:90];(way["railway"="rail"](51.155,6.425,51.200,6.460);node["railway"~"signal|station|halt|switch|milestone"](51.155,6.425,51.200,6.460););out body geom;'
```

2. Convert it. The last two arguments are the station names where a run starts and ends, as written in OSM:

```sh
dotnet run --project tools/Weltgleis.Import -- area.json content/routes/my-route.json "My route" "Station A" "Station B" \
  --dem data/dem/nrw --download
```

`--dem` adds heights and landscape from a folder with terrain model tiles. `--download` fetches the missing
tiles (about 2 MB per square kilometre). Without `--dem` the route is flat.

The game currently always loads the Mönchengladbach – Rheydt route; choosing among routes is still to come.

## Heights and landscape

The heights come from DGM1, the 1 m terrain model of Geobasis NRW
([download](https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/),
[dl-de/zero-2.0](https://www.govdata.de/dl-de/zero-2-0)). Only North Rhine-Westphalia is supported so far.

- In the route file every way has `ground`: heights above sea level in metres, evenly spaced from its first to
  its last node, about every 5 m. `originHeight` is the height that is zero in the scene. The game derives the
  height of the rails from these (see [physics.md](physics.md#height-of-the-track)).
- `<route>.terrain` next to it holds the landscape up to 600 m from the track: gzip, little endian, the bytes
  `WGTG`, then `minX`, `minZ`, `cell` (float64, metres, x east and z south), `columns`, `rows` (int32), `base`
  (float32, metres above sea level), then one int16 per cell corner, row by row from north to south: decimetres
  above `base`, each stored as the difference to the value before it. -32768 means no data.
- `walls` in the route file lists retaining walls. The import finds them in the terrain model: where the ground
  next to the line drops or rises faster than 1:1, too steep for an earth bank, a wall holds it. Each point is
  x, z, height of the foot and height of the top (metres above sea level). Seen along the points, the track is
  on the left. With `cut` the wall holds back higher ground beside the track, otherwise it holds up the track.

## Corrections

Objects keep their OpenStreetMap id, so corrections survive a new import as long as the object exists.

```json
{
  "ways": { "osm:way/123": { "speed": 27.78, "electrified": true, "bridge": false, "tunnel": false } },
  "nodes": { "osm:node/456": { "east": 0.5, "north": -1.0 } }
}
```

`speed` is in m/s and applies to both directions. Node offsets are in metres.

## What the import does not have yet

- Heights outside North Rhine-Westphalia, water, land use, buildings. Bridges are plain decks on piers, tunnels
  have no portals yet.
- Signals, platforms and level crossings.
- Where OpenStreetMap has no speed limit, the game shows "unknown".

## Licence

Route files are derived from OpenStreetMap: © OpenStreetMap contributors, available under the
[Open Database License](https://opendatacommons.org/licenses/odbl/1-0/). The same applies to corrections
taken from OpenStreetMap data.
