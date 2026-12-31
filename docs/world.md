# Downloads and the Route Creator

The game comes with an overview of the railway network in Germany: about 9,900 stations and the lines between them.
It has no routes yet: from the main menu there are two steps to one anywhere on it.

## Downloads

The map shows the network in sections, from one junction to the next. Click a section to choose it; Shift + click also
takes everything between it and the last one. Then download what you chose, or delete it again.

- Dark blue: has an overhead line. Brown: has none, so it takes the diesel locomotive.
- Green: on this computer. Yellow: not complete yet, "Continue the unfinished download" goes on from there.

When a new version of the game uses more of the map, "Update the map data" fetches it for the sections you have. Make
a route again to see it there; finished routes stay as they were.

A download can be stopped at any time, and a large file continues in the middle. It runs on while you drive.

Outside Germany, zoom in and press "Load the railways of this area". That adds everything in view to your overview.

## Route Creator

Click the stations in the order in which the train passes them: the start, anything on the way, the destination. The
stations on the way choose the line, for example Rheydt, Jüchen, Köln instead of Rheydt, Neuss, Köln. The orange line
shows which way it goes. "Create the route" works without a connection and takes seconds to a minute; after that the
route is in the main menu.

Finished routes do not need the downloads any more. Deleting a section leaves them as they are.

## What happens

1. **Overview.** Made from all main and branch lines in OpenStreetMap. Stations with the same name close together
   are one. It knows where trains cannot run through without changing direction.
2. **Section.** All tracks up to 350 m beside the line, signals, stations, switches, level crossings, rivers,
   lakes and the coast come from OpenStreetMap, together with the buildings up to 600 m and the land use, trees and
   villages up to 1 km, the roads up to 300 m and the platforms up to 200 m beside it. These are asked for in pieces of 8 km, because towns are large; the heights for the same strip come from the best terrain model, see below.
3. **Route.** The line through the stations is searched on the real tracks. Tracks more than 300 m beside it are left
   out. The landscape reaches 600 m on each side.

The same without the game, for testing:

```sh
dotnet run --project tools/Weltgleis.Import -- build <folder> content/network/germany.json.gz <start> [<via> ...] <destination>
```

### Updating the overview

`content/network/germany.json.gz` is made from Overpass answers. One question for all of Germany is too large, so ask
for strips (south, west, north, east) and give all answers to the tool; lines across the edges are joined:

```
[out:json][timeout:300];(way["railway"="rail"]["usage"~"^(main|branch)$"][!"service"](50.4,5.8,51.6,10.5);
node["railway"~"^(station|halt)$"](50.4,5.8,51.6,10.5););out body geom;
```

```sh
dotnet run --project tools/Weltgleis.Import -- network content/network/germany.json.gz strip-1.json strip-2.json ...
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

- `routes/`: finished routes, a few megabytes each. [Format](route-format.md). Corrections go into
  `overrides/<id>.json`.
- `network/` and `cache/dem/`: downloaded sections and their heights. About 7 MB per kilometre with DGM1, up to 0.3 MB of map; 20 to 45 MB
  for each GLO-30 tile, which covers one degree. Deleting a section also deletes the heights that no other one needs.
- `overview/`: railways loaded for other areas.
- `cache/map/`: pictures of the map.
- `packs/`: downloaded [scenery packs](pack-format.md) and the settings for them. `projects/`: those made in the
  [editor](editor.md). Nothing else has a copy of `projects/` until you share them.

- `trains/`: downloaded [vehicles and liveries](train-format.md), and the train you put together last (`train.json`).
- `my-vehicles/`: vehicles that you are [working on](train-format.md#trying-it-out).

## Scenery

What others have built by hand along a line comes by itself: when a route is opened, after downloading a section and
after making a route. Without a connection the game uses what is there. "Route Downloads", then "Scenery from others" shows all packs and
switches single ones off.

## The servers and their rules

| Data | Server | Rules the game follows |
|------|--------|------------------------|
| Map pictures | tile.openstreetmap.org | [Tile usage policy](https://operations.osmfoundation.org/policies/tiles/): only tiles in view, never in advance; kept at least 7 days; own user agent; attribution always visible |
| Railways, water | overpass.private.coffee | [Listed as open to applications](https://wiki.openstreetmap.org/wiki/Overpass_API#Public_Overpass_API_instances), unlike overpass-api.de; ovp.dresel.systems when that one is busy. One query per section or area, one at a time |
| Heights | state surveys, [Copernicus on AWS](https://registry.opendata.aws/copernicus-dem/) | One file at a time, each only once |
| Scenery packs | [weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world) on GitHub | The index when a route is opened, waiting six seconds at most; each version of a pack only once |

The game waits when a server is busy and tries again up to five times. If a server moves, write other addresses to `services.json`
in the user folder; `{z}`, `{x}` and `{y}` stand for the tile:

```json
{
  "overpass": "https://example.org/api/interpreter",
  "mapTiles": "https://example.org/{z}/{x}/{y}.png",
  "glo30": "https://example.org/copernicus-dem-30m/",
  "packs": "https://example.org/packs/",
  "packsRepository": "somebody/another-world",
  "trains": "https://example.org/trains/"
}
```

The servers see your IP address and the area you look at, as with any map in a browser. Nothing else is sent.
GitHub sees which packs you download, but not your route: the game reads the list of all packs and compares it itself.
The "Scenery" page behind "Route Downloads" can switch the automatic download off.

## Attribution

Every route carries the credits for its data (`attribution`), and the game shows them. Whoever passes a route on must
keep them. Routes are derived from OpenStreetMap and fall under the
[Open Database License](https://opendatacommons.org/licenses/odbl/1-0/).

## Limits

- 150 km, because the whole landscape is in memory at once. A route of 85 km takes about 10 seconds to open, 1 GB of
  memory and 0.75 GB of video memory. Longer lines need loading along the way.
- The earth is drawn flat around the middle of the route, which makes places far north or south of it slightly too
  wide or narrow: up to about 0.35 % for 18 km.
- Signals only work where a rule set exists, so far for Germany. Elsewhere none are shown.
- The sea is always at height zero, without tides. Mud flats are under water.
- Trains keep to the right where the map does not say anything about directions, also in countries with left-hand
  running, unless enough tracks near the route show it. See [route-format.md](route-format.md#corrections) to change it.
- Level crossings close about 40 seconds before the train arrives at the speed limit, in every country (an estimate).
  Barriers stand on the right-hand side of the road.
- No change of direction on the way, and no routes across the 180th meridian.
