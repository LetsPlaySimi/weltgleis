# Local API, version 1

The game serves the variable registry over HTTP and WebSocket on port 8470 (`--port N` changes it).
Cab controls, keyboard, gamepad and the API all use the same variables, so interlocks apply to all of them.

## Access

- By default only this computer can connect: <http://localhost:8470/> shows a simple remote cab.
- `--lan` also allows other devices, for example a tablet. They must add `?code=NNNNNN`; the game shows the
  full address. After 20 wrong codes, remote access is blocked until the game is closed.
- The connection is not encrypted. Use `--lan` only in a network you trust.
- A firewall may block the port. On NixOS `sudo nixos-firewall-tool open tcp 8470` opens it until the next
  firewall restart.
- Requests from web pages of other origins are refused.

## Endpoints

| Request | Result |
| --- | --- |
| `GET /api/v1/variables` | All variables: `name`, `kind`, `unit`, `writable`, `value`, `min`, `max` |
| `POST /api/v1/variables/{name}` with `{"value": 0.5}` | 204 done, 409 read-only or locked, 404 unknown |
| `GET /api/v1/ws` (WebSocket) | Server sends `{"values": {name: value}}` ten times a second; client sends `{"set": name, "value": number}` |

Switches are 0 or 1. The kind `text` has a string as its value and cannot be written. Values outside the range are limited to it.
`cab.brake_valve.position`: 0 release, 1 running, 2 service, 3 lap, 4 emergency.
`cab.brake_lever` is the same valve as one lever: -1 release, 0 running, up to 1 service, 2 emergency.
`world.rail_condition`: 0 dry, 1 wet, 2 leaves.
`loco.traction_lock`: why the motors would not pull, 0 nothing, 1 direction neutral, 2 no overhead line, 3 parking brake,
4 train brake applied, 5 no vehicle with a drive, 6 key not turned, 7 main switch off, 8 the train protection brakes, 9 doors released or not closed.
`cab.key`: 0 out, 1 inserted, 2 turned. Only a turned key lets `cab.reverser` leave neutral, and it can only be moved in
neutral. Both can only be moved up to 5 km/h.

`cab.main_switch`: 1 on. Locked if no vehicle needs an overhead line.
`cab.compressor`: 1 lets the compressors run when the train needs air (usual), 0 keeps them off. `train.compressor` is 1 while one runs,
`train.main_reservoir_pressure` is in bar.
`cab.horn.low`, `cab.horn.high`: 1 while the horn is held.
`cab.wiper`: 0 off, 1 with pauses, 2 slow, 3 fast. `cab.wiper.position` is the place of the blade, from 0 at rest to 1 at the other end.
`cab.doors.release_left`, `cab.doors.release_right`: 1 lets the passengers open the doors on that side, as seen from the leading cab. Only at a
standstill and with a vehicle that has doors; taking it back is always possible. `cab.doors.release` is both in one: 0 none, 1 left,
2 right, 3 both. `cab.doors.open` opens all released doors while it is 1,
`cab.doors.close` takes both releases back, which closes the doors.
`train.doors.left`, `train.doors.right`: how far the doors are open at most, from 0 to 1. `train.doors.locked` is 1 when none is released and all are closed.

`loco.*` is the first vehicle with a drive, except for the brake pressures, which are those in the cab. `train.traction_force`
and `train.dynamic_brake_force` are the sums over all locomotives.

`train.traction_force_max` and `train.dynamic_brake_force_max` are what the drives can reach at most, for bars on a display.

`train.line` and `train.destination` are what the [signs on the train](train-format.md#signs) say. The destination is the last station of the route
unless the player has written something else.

`track.station.next.*` is the next station on the route, `track.stop.*` the next one where the train calls (`name` and `distance`); without a
[timetable](timetable.md) that is the destination. Without a next
station its name is empty and its distance -1.
`world.time_of_day` is in seconds since midnight. The cab of the vehicle adds the page of each screen (`cab.screen.<id>.page`) and what
only it has (`cab.own.*`), see [cab-format.md](cab-format.md).

`timetable.next.*` is the stop ahead (`name`, `arrival`, `departure`), `timetable.here.*` the one at which the train stands (`name`,
`departure`). Times are in seconds since midnight, -1 if there is none. `timetable.delay` is in seconds, `timetable.points` are the points left.
`timetable.task`: 0 no timetable, 1 drive, 2 open the doors, 3 people get on and off, 4 wait for the time, 5 depart, 6 arrived at the last stop.

`track.speed_limit_kmh` is 0 where the limit is unknown. Writing a track point number to `route.destination.point` moves the
destination there if it can be reached without reversing.

Signals: `track.signal.next.*` and, for every main signal, `world.signal.<id>.state` and the
writable `world.signal.<id>.hold`. See [signals.md](signals.md#variables).

[Train protection](train-protection.md): `cab.sifa.pedal`, `cab.pzb.acknowledge`, `cab.pzb.release` and `cab.pzb.override` are 1 while
they are pressed. Lamps are `cab.sifa.lamp`, `cab.pzb.lamp_55`, `_70`, `_85`, `_40` (Befehl), `_500` and `_1000`, flashing ones change by
themselves. `cab.sifa.tone` and `cab.pzb.horn` are 1 while they sound, `cab.pzb.too_fast` and `cab.pzb.brakes` while the PZB warns of
the top limit or brakes, and `cab.pzb.limit_kmh` is the limit of now, 0 without one. All stay 0 when the protection is off.

Level crossings: `track.crossing.next.distance` is the distance to the next one on the route in metres (-1 if there is
none), `world.crossing.<id>.closed` goes from 0 (barriers open) to 1 (down).

`world.download.active` is 1 while a [download](world.md) runs or a route is being made, `world.download.progress`
goes from 0 to 1.
