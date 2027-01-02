# Architecture

## Layout

| Path | Purpose | Status |
|------|---------|--------|
| `core/` | Physics, track network, signalling, variable registry. Plain C#, no Godot. | started |
| `tests/` | Automated tests. | started |
| `game/` | Godot project: rendering, sound, input, menus, editor. | test drive |
| `content/` | Vehicles, routes, corrections and assets. | started |
| `protection/` | Train protection of a country, so far Sifa and PZB 90. Plain C#, see [train-protection.md](train-protection.md). | started |
| `geo/` | Import of map, elevation and land cover data; scenery packs, vehicles. | OSM, heights, land use, making routes, packs, vehicles |
| `api/` | Local HTTP and WebSocket server. | version 1 |
| `tools/` | Command line tools. | importer, pack checker |

What the things beside the line are made of, and why no two places look the same, is described in [models.md](models.md).
Where trains call and when is described in [timetable.md](timetable.md).
How it sounds is described in [sound.md](sound.md).
How the game gets onto an iPad and is driven with fingers is described in [ipad.md](ipad.md).

## Principles

1. **The train is not an engine physics body.** It moves along the track curve, computed in `core/`
   with double precision. Godot only draws the result.
2. **Vehicles are data.** Mass, traction, brakes, sounds, models and displays are described in files.
3. **One variable registry.** Cab controls, displays, input devices and the API all read and write the
   same named values. What is not registered does not exist.
4. **The world is layered:** generated data, then community packs, then local changes.
   Packs only say what is different, so better generated data also reaches places with a pack. See
   [pack-format.md](pack-format.md).
5. **Country rules are modules.** Signalling and train protection for one country are never hard-coded
   into the core.
6. **Floating origin** keeps large worlds precise without a custom engine build: `WorldOrigin` moves the world back when the
   train has gone 800 m. Places on the screen are not places on the route; `ToLocal` of a node in the world converts them.
