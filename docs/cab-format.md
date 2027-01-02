# Cabs, version 1

A vehicle can have a cab that works: levers that can be dragged, buttons, gauges, lamps and screens. The model says what it looks
like, and the file `cab.json` beside it says what each part does.

```
vehicles/class-101/
  model.glb        with everything of the cab in the empties cab_front and cab_rear
  cab.json         what the parts do
  cab/arrow.png    pictures for the screens, if there are any
```

Everything in a cab is connected to the variables of the simulation, the same that the keyboard, a gamepad and the
[local API](api.md) use. If a tablet moves the power lever, the one in the cab moves as well. This prints all of them:

```sh
dotnet run --project tools/Weltgleis.Packs -- variables
```

A vehicle without `cab.json` gets a plain cab. [content/cabs/plain.json](../content/cabs/plain.json) describes that one in the same
way and is a longer example, with two screens and three pages.

## The model

- An empty `cab_front` contains all parts of the cab at the front, and `cab_rear` those at the other end if there are cabs at both.
- **Copy the first cab for the second one**, turned around. Blender calls the copies `lever_power.001` and so on; the game ignores such a
  number, so one description is enough for both. The driver always sits in the one at the head of the train.
- An empty `driver_eye` is where the eyes of the driver are. The driver looks out of the front.
- Every part that moves is an object of its own (or an empty with several objects in it) with its **origin at the pivot**. The model shows
  it in the position in which turn and slide are 0.
- A screen is a flat rectangle. Its UV map covers the whole picture, 0 to 1 in both directions, upright as the driver sees it.
- The body needs windows to look out of: holes or transparent glass. It stays visible from inside.
  Make the glass an object of its own: an object that is transparent all over casts no shadow, so the sun shines into the cab.
- Keep parts that lie on each other 1 mm apart or more, and let screens lie a little deeper than their frames, or they flicker.
- Names of parts have small letters, digits and `_`.

## cab.json

```json
{
  "format": 1,
  "variables": [
    { "name": "fan", "max": 2 }
  ],
  "controls": [
    { "part": "lever_power", "kind": "lever", "name": "Power", "variable": "cab.combined_lever", "positions": [0],
      "turn": { "axis": "x", "points": [[-1, -40], [0, 0], [1, 40]] } },
    { "part": "switch_fan", "kind": "switch", "name": "Fan", "variable": "cab.own.fan", "positions": [0, 1, 2],
      "turn": { "axis": "z", "points": [[0, 0], [2, 90]] } },
    { "part": "button_sand", "kind": "button", "name": "Sand",
      "press": [{ "set": "cab.sander" }], "release": [{ "set": "cab.sander", "to": "0" }],
      "slide": { "axis": "z", "points": [[0, 0], [1, -0.005]] } }
  ],
  "gauges": [
    { "part": "needle_pipe", "value": "loco.brake.pipe_pressure", "turn": { "axis": "y", "points": [[0, 130], [10, -130]] } }
  ],
  "lamps": [
    { "part": "lamp_slip", "on": "loco.wheel_slip", "colour": "#ffb020", "blink": true }
  ],
  "screens": [
    {
      "part": "screen_main", "id": "main", "size": [800, 600],
      "pages": {
        "drive": {
          "keys": { "key_1": [{ "page": "trip" }] },
          "elements": [
            { "type": "dial", "at": [260, 260], "radius": 220, "value": "loco.speed_kmh", "max": 230, "step": 10, "numbers": 50,
              "marks": [{ "value": "cab.afb.speed_kmh", "colour": "#40a0ff", "when": "cab.afb.speed_kmh > 0" }] },
            { "type": "text", "at": [520, 80], "text": "AFB {cab.afb.speed_kmh:0} km/h", "size": 34 },
            { "type": "bar", "at": [520, 120], "size": [60, 300], "value": "train.traction_force", "max": "train.traction_force_max" }
          ]
        },
        "trip": {
          "keys": { "key_1": [{ "page": "drive" }] },
          "elements": [
            { "type": "text", "at": [40, 80], "text": "Next: {track.station.next.name}", "size": 34 }
          ]
        }
      }
    }
  ]
}
```

### Movements

`turn` is in degrees and `slide` in metres. `points` are pairs of a value and a position, with rising values; in between the game
interpolates. `axis` is `x`, `y` or `z` of the part **as Blender shows it** (local axes). In a cab that has not been turned, with the front
towards -Y, turning around X by a positive angle pushes the top of a lever away from the driver, and turning around Y by a positive
angle is anticlockwise for the driver.

### Controls

| `kind` | What it does | Fields |
| --- | --- | --- |
| `lever` | Is dragged with the mouse or moved with the wheel, and stays there | `variable`, `turn` or `slide`. It clicks into the `positions` when it is let go near one. With `"springs": true` it always goes back to the first of them. |
| `switch` | Goes to the next of its `positions` with every click (0 and 1 if there are none) | `variable`, maybe `turn` or `slide` |
| `button` | Does something while it is pressed | `press`, `release`, maybe `turn` or `slide` for the values 0 and 1 |

`name` appears beside the mouse. A lever goes no further than its `points` and its variable allow.

An action is `{ "set": "variable", "to": "formula" }`, where `to` is 1 if left out, or `{ "page": "name" }`. Outside a screen the latter
needs `"screen": "id"` too.

`cab.key` is the key: 0 out, 1 inserted, 2 turned. In a cab with a control for it the train is parked at the start, and a direction can only
be chosen once the key is turned. A cab without one is ready from the beginning.

`cab.brake_lever` is the driver's brake valve as one lever: -1 fill, 0 running, up to 1 service braking, 2 emergency.

### Variables of the cab itself

`variables` are for things that the simulation knows nothing about, such as a fan or a reading light. They are called `cab.own.<name>`
everywhere else and have `min` (0), `max` (1), `start` (0), `unit` and `whole` (true: only whole numbers).

### The tablet

`"tablet": { "at": [-0.62, -7.89, 2.493] }` says where a tablet with the [timetable](timetable.md) lies. The game brings the tablet
itself, 19.5 x 13.5 cm, so the model has nothing for it. A click on it opens the timetable in large. Without this line there is none.

`at` is the middle of its lower edge on the desk, in metres from the origin of `cab_front`, as Blender shows it. It lies flat; `lean` raises the upper edge, in
degrees, and `turn` turns it anticlockwise. Put it where the driver can see it, usually in the middle of the desk, and where it hides no gauge, lamp or
switch. The same place is used in the second cab.

### Screens

`size` is the size of the picture in pixels, at most 2048. Use the proportions of the part. `on` is a formula, and the screen is dark
while it is not true. `background` is a colour. `always` contains elements that are on every page, behind the others. The first page is shown
at the start. `cab.screen.<id>.page` is the number of the page, counted from 0, and can be set from elsewhere as well.

`keys` says what the **buttons around the screen** do while a page is shown, by the names of their parts. The same button can do something
else on every page. These parts are not listed among the `controls`.

All elements have `at` (pixels from the top left corner), and can have `colour`, `when` (a formula: only shown while it is true) and
`blink`. Later ones cover earlier ones.

| `type` | Fields |
| --- | --- |
| `text` | `text` with values in curly brackets, `size`, `align` (`left`, `centre`, `right`). `at` is on the line that the letters stand on. |
| `box` | `size`, `line` (only a frame of this width), `round` (radius of the corners) |
| `line` | `points` relative to `at`, `line` (width), `filled` |
| `bar` | `size`, `value`, `min` (a number), `max` (a formula), `across` (to the right instead of upwards), `reverse` (from the other end) |
| `dial` | `at` is the middle. `radius`, `value`, `min`, `max`, `from`, `to` (degrees clockwise from the top, -135 to 135), `step` (short lines), `numbers`, `numberSize`, `needleColour`, `marks` (pointers at the edge with `value`, `colour`, `when`) |
| `picture` | `size`, `file` such as `cab/arrow.png`. `colour` tints it. |
| `button` | For touch screens: `size`, `press`, `release`, `text`, `textSize`, `background` |

### Formulas

Wherever a value is shown, there can be a formula instead of the name of a variable: `train.traction_force / 1000`,
`loco.speed_kmh > track.speed_limit_kmh + 3 and track.speed_limit_kmh > 0`, `cab.reverser == 1 ? 10 : 20`.

There are `+ - * / %`, `< <= > >= == !=`, `and`, `or`, `not`, `condition ? this : that`, brackets, and the functions `min(a, b)`, `max(a, b)`,
`abs(a)`, `round(a)` and `floor(a)`. True is 1 and false is 0. Dividing by zero gives 0. A formula can only calculate, nothing else, so a
downloaded cab cannot do any harm.

In a text, a format can follow behind a colon: `{loco.speed_kmh:0}`, `{loco.brake.pipe_pressure:0.0}`, `{x:+0}` with a plus sign,
`{world.time_of_day:time}` for 12:34:56 and `:clock` for 12:34. Variables of the kind `text`, such as `track.station.next.name`, can
only be shown, not calculated with.

### Languages

The texts on the screens are in English. `languages` has them in others, by the text as it stands in the elements, values included:

```json
"languages": {
  "de": { "Next: {track.station.next.name}": "Nächster Halt: {track.station.next.name}", "Traction": "Zugkraft" }
}
```

A livery chooses one of them with `"language": "de"` in its `livery.json`, so that the same locomotive speaks German for one railway and
Czech for another. What has no translation stays in English.

## Trying it out

`Weltgleis.Packs check-trains` (see [train-format.md](train-format.md#trying-it-out)) finds parts that the model does not have, variables
that do not exist and mistakes in formulas. The game itself leaves out what it does not understand and writes a warning, so that a cab
made for a newer version still works.

The values are only as many as the simulation has. There is nothing yet for pantographs and lights.
