# The display over the game

What a driver needs while driving, drawn over the world (`game/scripts/Driving`). The screen is 1920 points wide.

- **`SpeedDial`**: the speed as an arc and as a number. The limit stands as a board at its place on the scale. An amber mark shows a lower
  limit within 1500 m. The arc turns red at more than 3 km/h above the limit. The steps below the number are the combined lever.
- **`TrackPlate`**: the track ahead as a line, with the next lower limit, the next main signal and the stop. Near things get more room: a place
  on the line is the square root of the distance, and 4 km are its end (`DisplayLayout` in the core, with tests). What is farther away waits at
  the end. Below the line are the lamps of the train protection and the speed it supervises. A red frame marks what matters now.
  With a [timetable](timetable.md) the time now stands above the train, and above the stop when it should be there. An amber figure behind it is the
  delay in full minutes.
- **`Hud`** puts them in their places, adds warnings and holds the table with all values.

Rules that keep it calm:

- White on dark glass. A colour means that something is on or wrong (`HudPaint`).
- Nothing glows, and nothing is a box that need not be one. A lamp that is out is a word.
- No part changes its size while driving. Every distance stands there only once.
- The lettering is DINish Condensed, close to the DIN 1451 of German signs and instruments.
