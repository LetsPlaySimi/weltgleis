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
dotnet run --project tools/Weltgleis.Import -- area.json content/routes/my-route.json "My route" "Station A" "Station B"
```

The game currently always loads the Mönchengladbach – Rheydt route; choosing among routes is still to come.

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

- Heights: every route is flat until terrain and elevation data are added.
- Signals, platforms and level crossings.
- Where OpenStreetMap has no speed limit, the game shows "unknown".

## Licence

Route files are derived from OpenStreetMap: © OpenStreetMap contributors, available under the
[Open Database License](https://opendatacommons.org/licenses/odbl/1-0/). The same applies to corrections
taken from OpenStreetMap data.
