# Routes from the world map

F4 opens a map of the world. A click on two stations up to 30 km apart (in a straight line) makes a route: the game
downloads the data, builds the line and lists it next to the map. You can close the map and drive meanwhile.
While the map is open, the train waits.

## What happens

1. **Railways.** All tracks, stations, switches and signals around both places come from OpenStreetMap.
2. **The line.** The nearest station (up to 3 km from the click) with running tracks is taken at each end. The line
   between them must work without reversing. Tracks more than 300 m beside it are left out.
3. **Water.** Rivers and lakes drawn as areas, also from OpenStreetMap.
4. **Heights.** The best terrain model that covers the whole line, see below.
5. **Landscape.** 600 m on each side of the tracks, then everything is saved.

Everything downloaded is kept. If you stop, lose the connection or close the game, "Continue the interrupted route"
goes on from there; a large file continues in the middle.

The same without the game, for testing:

```sh
dotnet run --project tools/Weltgleis.Import -- build <folder> <latitude,longitude> <latitude,longitude>
```

## Heights

| Where | Model | Spacing | What to expect |
|-------|-------|---------|----------------|
| North Rhine-Westphalia, Rhineland-Palatinate | DGM1 of the state surveys | 1 m | Embankments, cuttings and walls as they are |
| Rest of the world | Copernicus GLO-30 | 30 m | Hills and valleys fit, details do not |

GLO-30 is a surface model: it includes trees and roofs. Compared with DGM1 along our two test lines, the resulting
track is off by about 1.8 m in height and 2.5 to 3.4 ‰ in gradient (root mean square), at worst by 5 m. The game
says so in the line "Heights". A line that leaves the area of the detailed models uses GLO-30 throughout, because
mixing both would put steps into the track.

## Where things are stored

In the user folder of the game (`~/.local/share/godot/app_userdata/Weltgleis` on Linux,
`%APPDATA%\Godot\app_userdata\Weltgleis` on Windows,
`~/Library/Application Support/Godot/app_userdata/Weltgleis` on macOS):

- `routes/`: finished routes, a few megabytes each. Same [format](route-format.md) as the built-in ones, so
  corrections in `overrides/<id>.json` work too.
- `cache/`: downloaded data. About 7 MB per kilometre with DGM1; 20 to 45 MB for each GLO-30 tile, which covers one
  degree. The button on the map deletes it. Finished routes do not need it.

## The servers and their rules

| Data | Server | Rules the game follows |
|------|--------|------------------------|
| Map pictures | tile.openstreetmap.org | [Tile usage policy](https://operations.osmfoundation.org/policies/tiles/): only tiles in view, never in advance; kept at least 7 days; own user agent; attribution always visible |
| Railways, water | overpass.private.coffee | [Listed as open to applications](https://wiki.openstreetmap.org/wiki/Overpass_API#Public_Overpass_API_instances), unlike overpass-api.de. Two queries per route, answers kept for a week |
| Heights | state surveys, [Copernicus on AWS](https://registry.opendata.aws/copernicus-dem/) | One file at a time, each only once |

The game waits when a server is busy and tries again up to three times. If a server moves, write other addresses to `services.json`
in the user folder; `{z}`, `{x}` and `{y}` stand for the tile:

```json
{
  "overpass": "https://example.org/api/interpreter",
  "mapTiles": "https://example.org/{z}/{x}/{y}.png",
  "glo30": "https://example.org/copernicus-dem-30m/"
}
```

The servers see your IP address and the area you look at, as with any map in a browser. Nothing else is sent.

## Attribution

Every route carries the credits for its data (`attribution`), and the game shows them. Whoever passes a route on must
keep them. Routes are derived from OpenStreetMap and fall under the
[Open Database License](https://opendatacommons.org/licenses/odbl/1-0/).

## Limits

- 30 km, because the whole landscape is in memory at once. Longer lines need loading along the way.
- Signals only work where a rule set exists, so far for Germany. Elsewhere none are shown.
- The sea is not drawn as water; only areas tagged `natural=water` are.
- No change of direction on the way, and no routes across the 180th meridian.
