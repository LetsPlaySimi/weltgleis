# Signals

Signals come from OpenStreetMap (`railway=signal`). The import keeps every signal that stands on a track and says
for which direction it is meant, with its tags. Only `position` is changed: OpenStreetMap gives the side of the mast
as seen along the way, the route file as seen from the train. What the tags mean is not built into the code: that is
a **rule set**, one data file per country in `content/signals/`.

## What the game does with them

- A main signal protects the block up to the next main signal of the route.
- It clears only for the route that is set, from the train to the destination. It shows stop when the train has
  passed it, when another train is in its block, when it lies beyond the destination, when it does not belong to
  the route or when someone holds it (N holds or releases the next one).
- It shows "slow" when the route takes the diverging side of a switch before the next main signal. Which side that
  is follows from the shape of the track: over 40 m, the leg that bends away from how the track ran before.
- A distant signal announces the next main signal. On the mast of a main signal at stop it is dark.
- A signal shows only what the map says it can show (`main:states`). An exit that knows no "proceed" clears as
  "slow", and a signal with neither a "slow" aspect nor a speed display clears as "proceed".
- The speed of a "slow" signal is the highest figure of its display that the speed limit over the switch allows. If
  the limit is unknown it is the lowest figure, and without a display it is `slowSpeedKmh`.
- A shunting signal clears together with the main signal whose route it lies in. It does not end a block and distant
  signals do not announce it.
- Passing a signal at stop is counted and shown. With the PZB switched on the train is stopped, see [train-protection.md](train-protection.md).

This is a simplified block system. It has no overlaps, no flank protection, no routes through stations that are
set one by one, and no timetable. There are no other trains yet.

## Rule sets

```json
{
  "format": 1,
  "name": "Germany (ESO)",
  "slowSpeedKmh": 40,
  "digitUnitKmh": 10,
  "types": {
    "DE-ESO:hp": { "aspects": [
      { "name": "Hp0", "own": "stop", "lamps": [ { "colour": "red" } ] },
      { "name": "Hp1", "own": "proceed", "lamps": [ { "colour": "green", "y": 1 } ] }
    ] },
    "DE-ESO:lf7": { "board": { "shape": "square", "background": "white", "text": "black" } }
  }
}
```

- `types` is keyed by the OpenStreetMap value of `railway:signal:main`, `:combined`, `:distant`, `:minor`,
  `:speed_limit` or `:speed_limit_distant`.
- A type has either `aspects` or a `board`.
- The first aspect wins whose conditions hold: `own` is what this signal says, `next` what the following main
  signal says, both `stop`, `slow` or `proceed`. A condition left out always holds. The part of the name before
  the first space is matched against `main:states`, so `Ks1 blinking` is the state `ks1`.
- A lamp has a `colour` (`red`, `yellow`, `green`, `white`), a place `x`, `y` in lamp spacings from the middle of
  the head and may be `blinking`.
- `shunting` marks signals that stop trains but do not end a block.
- `withSignal` marks boards whose speed is part of what the main signal on the same mast says (Zs 3). Others, such as
  Lf 7, stand for themselves.
- `key` and `title` put a type into the lists of the [editor](editor.md): the key it belongs to, such as `main`, and what to call it.
- Boards show a speed divided by `digitUnitKmh`. `shape` is `square` or `triangle`.

The German rules follow the Eisenbahn-Signalordnung for H/V and Ks signals, simplified. Comments are allowed in
the file.

## Variables

| Variable | Meaning |
| --- | --- |
| `track.signal.next.distance` | Metres to the next main signal of the route, -1 if there is none |
| `track.signal.next.state` | 0 stop, 1 slow, 2 proceed, -1 none |
| `track.signal.next.speed_kmh` | Speed that goes with "slow", otherwise 0 |
| `track.signal.passed_at_stop` | How many signals the train has passed at stop |
| `world.signal.<id>.state` | State of a main signal, by its OpenStreetMap node id |
| `world.signal.<id>.hold` | Writable: 1 keeps the signal at stop |

## Where signals stand

A signal stands 2.7 m to the right of its track, or on the left if the map says `position=left`. Between two close tracks it
stands halfway. If the map names no side and there is no room on the right, it goes to the left.

Signals hang from a gantry if the map says so (`position=bridge` or `overhead`), or if a mast would be less than 2.2 m from
the middle of a track. Signals within 5 m along the line and on neighbouring tracks share one. Its posts stand outside
the tracks, at least 2.5 m from the middle of any; a single signal gets one post and an arm where that is close enough. Low
signals and boards without lamps stay on the ground, unless the map hangs them up.

A signal on a platform hangs from the roof if there is one at that place, at least 0.75 m from the edge. Its heads and boards
are side by side there, because there is no room for one above the other. All these distances are estimates.

## Correcting signals

OpenStreetMap has gaps and mistakes. The [editor](editor.md) can change, remove and add signals. By hand, a file in `overrides/` in the user folder (see [route-format.md](route-format.md)) can
change the tags of a signal or remove it; a tag set to `null` is removed.

```json
{
  "signals": {
    "osm:node/123": { "tags": { "main:states": "DE-ESO:hp0;DE-ESO:hp1", "position": "left" } },
    "osm:node/456": { "remove": true }
  }
}
```
