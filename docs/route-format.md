# Route files and corrections

A route file holds a track network imported from OpenStreetMap. The game comes without any; the
[Route Creator](world.md) makes them and puts them into `routes/` in the user folder. Corrections in
`overrides/<route>.json` beside it are applied on top.

## Importing

Players use the Route Creator. The steps below make the files one by one, for tests and for working on the import.

1. Download the area from the Overpass API (south, west, north, east):

```sh
curl -o area.json -A weltgleis-import https://overpass.private.coffee/api/interpreter --data-urlencode \
  'data=[out:json][timeout:90];(way["railway"="rail"](51.155,6.425,51.200,6.460);node["railway"~"signal|station|halt|switch|milestone"](51.155,6.425,51.200,6.460););out body geom;'
```

2. Convert it. The last two arguments are the station names where a run starts and ends, as written in OSM:

```sh
dotnet run --project tools/Weltgleis.Import -- area.json data/my-route.json "My route" "Station A" "Station B" \
  --dem data/dem/nrw --download
```

`--dem` adds heights and landscape from a folder with terrain model tiles, `--source` names where they come
from (see below, default `nrw`). `--download` fetches the missing tiles (about 2 MB per square kilometre).
Without `--dem` the route is flat. `--margin` sets how far the landscape reaches from the track (default 600 m).

`--water` adds rivers and lakes from a second Overpass answer:

```sh
curl -o water.json -A weltgleis-import https://overpass.private.coffee/api/interpreter --data-urlencode \
  'data=[out:json][timeout:90];(way["natural"="water"](50.045,7.70,50.165,7.80);relation["natural"="water"](50.045,7.70,50.165,7.80););out geom;'
```

The main menu lists the routes in `routes/` in the user folder that also have a `<route>.info.json` with name, length and
ends, which the Route Creator writes last. `godot-mono --path game -- --route <file name without .json>` starts with a
particular one. For an example see the [route of the tests](../tests/Weltgleis.Core.Tests/Routes/README.md).

The file keeps the points as they are on the map. A curve there is a row of straight pieces, often 100 m long; the game
lays an arc over each of them so that one runs into the next without a corner, and may move the points by a few
decimetres for that (`TrackCurves`). Heights are measured along the arcs.

Where the map says in which direction trains usually use a track (`railway:preferred_direction`), the route follows it.
Elsewhere trains keep to the right if there is a second track beside theirs, or to the left if `keepLeft` is set. The
Route Creator sets it when the tracks with a direction in the same area show left-hand running.

## Heights and landscape

The heights come from DGM1, the 1 m terrain model of the German state surveys. Two states are supported:

| `--source` | State | Download | Licence |
|------------|-------|----------|---------|
| `nrw` | North Rhine-Westphalia | [Geobasis NRW](https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/) | [dl-de/zero-2.0](https://www.govdata.de/dl-de/zero-2-0) |
| `rp` | Rhineland-Palatinate | [LVermGeoRP](https://geobasis-rlp.de/data/dgm1/current/tif/) | [dl-de/by-2-0](https://www.govdata.de/dl-de/by-2-0), must be credited |

- In the route file every way has `ground`: heights above sea level in metres, evenly spaced from its first to
  its last node, about every 5 m. `originHeight` is the height that is zero in the scene. The game derives the
  height of the rails from these (see [physics.md](physics.md#height-of-the-track)). `heightSpacing` is there if the
  heights come from a coarse model: metres between its heights.
- `<route>.terrain` next to it holds the landscape around the track, in cells of 5 m (10 m for areas over 40 km², 20 m over 600 km²): gzip, little endian, the bytes
  `WGTG`, then `minX`, `minZ`, `cell` (float64, metres, x east and z south), `columns`, `rows` (int32), `base`
  (float32, metres above sea level), then one int16 per cell corner, row by row from north to south: decimetres
  above `base`, each stored as the difference to the value before it. -32768 means no data. If there is water,
  one bit per cell corner follows, in the same order, lowest bit first. The height of a water corner is the
  level of the water; the game digs the bed 1.5 m below it (an estimate, only for the looks).
- `<route>.scenery` holds what stands and grows there, see [below](#woods-towns-roads-and-stations).
- `walls` in the route file lists retaining walls. The import finds them in the terrain model: where the ground
  next to the line drops or rises faster than 1:1, too steep for an earth bank, a wall holds it. Each point is
  x, z, height of the foot and height of the top (metres above sea level). Seen along the points, the track is
  on the left. With `cut` the wall holds back higher ground beside the track, otherwise it holds up the track.
- `signals` lists the signals on the tracks: OpenStreetMap node id, `x`, `z`, the direction of travel they are
  meant for (`dx`, `dz`), `ref` and `tags`, the OSM keys after `railway:signal:`. See [signals.md](signals.md).
- `crossings` lists the level crossings: `id`, the `nodes` at which the road crosses a track, `road` (its course as x
  and z, up to 45 m beyond the last track), `width` in metres, `unpaved`, `barrier` (`half` or `full`), `lights` and
  `crosses`. Where OpenStreetMap has no width, it is a usual one for the kind of road (an estimate).
- Ways with `tunnel` become vaults with a portal at each end; tracks up to 6.5 m apart share one bore. Where the
  measured hill is too thin to hide a tunnel, the game puts earth over it.

## Woods, towns, roads and stations

`<route>.scenery` is made from OpenStreetMap. The Route Creator does it by itself. For a route made with the tool, ask
Overpass for the area with `out geom` (the filters are in `OverpassClient.LandAsync` and `RoadsAsync`) and add the answers:

```sh
dotnet run --project tools/Weltgleis.Import -- land data/my-route.json land.json roads.json
```

- **Land cover** on a grid of 10 m or coarser: meadow, field, broadleaf, conifer and mixed forest, scrub, heath, wetland,
  park, gardens, orchard, vineyard, town, works, sand and rock. Where areas overlap, the smallest one counts.
- **Buildings** as boxes of the same ground area as on the map, with a flat or gabled roof. Heights come from `height` or
  `building:levels`; without them they are guessed from the kind and size of the building (estimates).
- **Made up houses** fill residential areas and villages that have no building on the map within 120 m.
- **Single trees** and rows of trees. All others are not stored: the game places them by the land cover, always in the
  same way (`Planting`). None stand within 8 m of a track, on a road at a level crossing or in a building.
  Buildings that would stand on the track are left out, which includes halls over stations.
- **Roads** up to about 300 m from the tracks, further away houses and trees hide them. They lie on the ground, which is
  levelled below them, stop at a track and go through under its bridges. Bridges for roads run straight from end to end and
  at least 7 m above the rails (estimate). Terrain models leave out bridges and often the ends of their ramps, so the roads that
  lead to a bridge are taken up to it on a bank, at most 8 % steep, or 35 % for paths (estimates). Road tunnels and pavements beside a road are left out.
- **Platforms** as cuts at right angles to them. The game moves their edges to 1.7 m from the middle of the track as it lays
  it, and takes the height from the rails. The roof is where the map has one (`covered`, or a roof or station building
  over it). In stations with three or more platforms, long ones without that information get a roof over the middle half
  (estimate). Platforms without any roof get a shelter. Underground platforms are left out.

The file is gzip, little endian: the bytes `WGSC`, the format (int32, now 2), `minX`, `minZ`, `cell` (float64), `columns`,
`rows` (int32), one byte of land cover per cell from north to south, the number of buildings (int32), then for each `x`,
`z` (int32), width, depth, turn, height of the walls, height of the roof (uint16) and use (byte), then the number of trees
(int32) and for each `x`, `z` (int32). Format 2 goes on with the number of roads and for each width (uint16), surface (byte), bridge
(byte), the number of points and the points; then the number of platforms and for each the station, the track numbers and the
country (strings, each with its length in front), height above the rails, begin and end of the roof from 0 to 1 (float32), the
number of cuts, all left ends and all right ends. Lengths are in decimetres if not said otherwise and a full turn is 65536.
The numbers of the kinds are those of `LandCover`, `BuildingUse` and `RoadSurface` in the core. Routes without this file still work and are bare meadow with a few
trees.

### How stations look in a country

A file in `content/stations/` describes the stations of one or more countries. The import asks OpenStreetMap in which country
each station is.

```json
{
  "format": 1,
  "name": "Germany",
  "countries": ["DE"],
  "platformHeight": 0.76,
  "sign": { "background": "#123f8c", "text": "#ffffff" }
}
```

`platformHeight` is in metres above the rails and counts where the map has no `height`. `sign` gives platforms signs with the
name of the station, and with the track numbers if the map has them; without it there are none. Other countries have
platforms of 0.55 m and no signs until somebody adds a file.

## Corrections

Objects keep their OpenStreetMap id, so corrections survive a new import as long as the object exists.

```json
{
  "ways": { "osm:way/123": { "speed": 27.78, "electrified": true, "bridge": false, "tunnel": false } },
  "nodes": { "osm:node/456": { "east": 0.5, "north": -1.0 } }
}
```

`speed` is in m/s and applies to both directions. Node offsets are in metres. `"keepLeft": true` next to `ways`
makes trains keep to the left on lines with two tracks. Signals can be corrected too, see
[signals.md](signals.md#correcting-signals).

These files stay on your computer. A mistake of the map is better corrected in OpenStreetMap. Landscape and stations are changed in the
[editor](editor.md) and shared as [packs](pack-format.md).

## What the import does not have yet

- Detailed heights outside North Rhine-Westphalia and Rhineland-Palatinate, streams drawn only as
  lines. A wood or town whose edge is more than 1 km away on all sides is not found. Bridges are plain decks on piers, all portals look the same.
- The real shape of buildings, halls over stations, stairs and underpasses. Signals without `railway:signal:direction` or off the tracks are left out.
- Where OpenStreetMap has no speed limit, the game shows "unknown".

## Licence

Route files are derived from OpenStreetMap: © OpenStreetMap contributors, available under the
[Open Database License](https://opendatacommons.org/licenses/odbl/1-0/). The same applies to corrections
taken from OpenStreetMap data.
