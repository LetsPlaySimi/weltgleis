# Timetable

A drive has a timetable: when the train leaves, where it calls, and when it should be there. At the last stop the game says how the drive
was. The code is in `core/Weltgleis.Core/Timetables`, with tests; `TimetableScreen` and the display over the game show it.

## Where the train calls

The player chooses on the page "Your train" (`--timetable chosen|every|free` replaces it for one start):

| Choice | Stops |
| --- | --- |
| Chosen stations | The stations that the route was made of |
| Every station | Also every other station on the way that has a platform at this track |
| None | No timetable, no clock and no points |

`PlatformFinder` looks for platform edges where the train would touch them, 1.7 m beside the middle of the track. That also tells on which
side the doors have to open. The train stops in the middle of the platform. Stations closer than 400 m to another stop are left out,
because the map often has the same place twice.

## Times

`RunningTime` drives the line in steps of 10 m with the train as it is: power, adhesion, running and curve resistance, gradients, overhead
line, limits for the whole length of the train. It brakes with 0.5 m/s², less if the braked weight is below 100 % (estimates). Where
the map has no limit it takes 80 km/h (estimate).

`Timetable` adds 10 % and rounds up to full minutes. A stop lasts one minute, and the first departure comes one to two minutes after the
start. All of these are estimates that should let a player arrive on time who does not know the line.

It does not know the signals. Where they allow less than the line does, the spare time has to be enough.

The clock starts at the time of day of the computer and stands still while the game is paused. A new destination on the map makes a new
plan for what is ahead; what has happened stays.

## On the tablet

In the cab a tablet on the desk shows the time, the delay and the next three stops. A click on it opens the whole timetable, like the Tab key. Where it lies says
`cab.json` of the vehicle, see [cab-format.md](cab-format.md#the-tablet).

## At a stop

The train is at a stop when it stands within 60 m of the right place, marked by an "H" board. Then the doors on the side of the platform have to be
open for 15 s (estimate). Moving up a little is allowed: what counts is where the train stands in the end. Whoever runs more than 60 m past
has missed the stop.

## Points

A drive starts with 100 points. These are rules of the game, not of a railway.

| What | Cost |
| --- | --- |
| Late at a stop | 2 for each full minute, at most 10 at each stop |
| Left before the time, or before everybody had got on | 10 each |
| Missed stop | 20 |
| Doors opened on the wrong side | 10 |
| Stopped in the wrong place | 1 for each 10 m, at most 5 |
| More than 3 km/h too fast | 1 for each 5 s, at most 30 |
| Stopped by the train protection | 10 |
| Emergency brake while moving | 5 |
| Signal passed at stop | 25 |
