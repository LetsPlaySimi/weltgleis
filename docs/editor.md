# The editor

Everything beside the track can be changed in the game: buildings, platforms, roads, trees, signals and the ground
itself. The changes form a **pack**, which others can download. The format is in [pack-format.md](pack-format.md).

## Opening it

- In the main menu, **Scenery Editor**: choose a route and a station, then **Build here**. No train is needed.
- While driving, Esc and then **Edit the surroundings**. **Drive** leads back to the start of the route.

First choose a pack: start a new one, go on with one of yours, or improve one that somebody else has shared. One pack
for one place, such as a station, works best. Changes are saved by themselves.

## Moving around

| | |
|---|---|
| Right mouse button | look around |
| W A S D, E Q | fly, up and down |
| Shift | five times as fast |
| + and - | faster and slower |
| Wheel | forwards and backwards |

## Tools

**1 Select.** Click something to see its properties; an orange outline shows what is selected, in its real colours. Drag
it to move it; lines and areas also by their corners. R turns
it by 15 degrees, T by one, with Shift the other way. Page up and down lift it, Ctrl+D copies, Del deletes. Click a
building or platform from the map and choose **Change it** to get your own copy in its place, or **Remove it**. Signals
from the map can be given another type or be removed.

**2 Place.** Choose something and click. Things near a track turn towards it. What is put on a platform keeps its height above
the rails. For lines, click the start and the end: beside a track they follow the rails, and platforms end exactly at
the right distance from them. Elsewhere click as many points as needed and press Enter. Signals go on the track, for
the direction in which you look; R turns them round.

**3 Ground.** Hold the left button and paint: raise, lower, level, smooth, water, or what grows there. Ctrl and the wheel
change the size of the brush. The track and its bank stay as they are.

**4 Remove.** Clears trees, buildings, roads, platforms or retaining walls of the map in a circle. **Bring back the
original** takes back what your pack has cleared or painted there.

Ctrl+Z and Ctrl+Y undo and redo.

## Own models and pictures

**Own model** takes binary glTF (`.glb`, for example from Blender) with everything inside, one unit being one metre.
**Own picture** takes PNG, JPEG or WebP, for signs and posters. The game asks who made the file and which licence it has.

## Sharing

**Share ...**, then **Send to GitHub**. The game opens a pull request in
[weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world) in your name. That needs an account on GitHub and its
command line tool: install [gh](https://cli.github.com) and run `gh auth login` once. The game asks the tool for access when you
send something and does not store it. Sending again after more changes updates the pull request, or opens a new one if the first is merged.

Without an account, **Open the folder of the pack** shows the files, which somebody else can send.

What is welcome is in the
[rules of weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world/blob/main/CONTRIBUTING.md).

## What it cannot do

- Move or add tracks. They come from [OpenStreetMap](https://www.openstreetmap.org); a mistake that is corrected there is
  corrected for everybody.
- Dig finer than the grid of the ground, which has a point every few metres.
- Things look as simple as the rest of the landscape, unless they are own models.
