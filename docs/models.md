# Models and materials

How the things beside the line are built, what they were measured against, and how they come to look different from place to
place. Trains and cabs are not covered here.

All of it can be switched off in the settings, see [Settings](#settings). The showcase is one scene with a piece of everything:

    godot-mono --path game -- --showcase

W A S D, E and Q move, Shift is faster, the right mouse button turns. `--views` and `--shots` take pictures and measure, in the
showcase and on every route, see `game/scripts/ViewTour.cs`.

## References

The photos were only looked at. None of them is in the repository or used as a texture. All are on Wikimedia Commons.

| Object | Photo | Author, licence | What it shows |
|--------|-------|-----------------|---------------|
| Track | [Beton und Holzschwellen Stuttgart Vaihingen Bahnhof](https://commons.wikimedia.org/wiki/File:Beton_und_Holzschwellen_Stuttgart_Vaihingen_Bahnhof.jpg) | Jonathan Müller, CC BY-SA 4.0 | concrete and wooden sleepers side by side, dark brown rails, rusty clamps |
| Track | [Betonschwellengleis mit Oberbau W](https://commons.wikimedia.org/wiki/File:J35_514_Betonschwellengleis_mit_Oberbau_W.jpg) | Falk2, CC BY-SA 3.0 de | clamps, sleeper shape, brown dust beside the rails |
| Track | [Spannbetonschwelle](https://commons.wikimedia.org/wiki/File:Spannbetonschwelle.jpg) | Störfix, CC BY-SA 3.0 | a whole sleeper |
| Platform | [Haltepunkt Praest](https://commons.wikimedia.org/wiki/File:2019-08-05_Haltepunkt_Praest_Richtung_Emmerich.jpg) | Fantaglobe11, CC BY-SA 4.0 | white line at the very edge, a second one behind it, stripes between them, patched asphalt |
| Platform | [Rheydt Hauptbahnhof](https://commons.wikimedia.org/wiki/File:2017-06-02_Rheydt,_Hauptbahnhof_(03)_(freddy2001).jpg) | freddy2001, CC BY-SA 3.0 | beige blocks, edge stones, one white line set back from the edge, lattice masts |
| Mast | [Blue Revisited 2018 (23)](https://commons.wikimedia.org/wiki/File:Blue_Revisited_2018_(23).JPG) | Wald-Burger8, CC BY-SA 4.0 | green batten mast on a concrete block |
| Mast | [Stützpunkt Re 100](https://commons.wikimedia.org/wiki/File:J39_054_St%C3%BCtzpunkt_Re_100.jpg) | Falk2, CC BY-SA 4.0 | cantilever with brown insulators on a rusty mast |
| Signal | [Lichtsignale Main-Weser-Bahn Berkersheim](https://commons.wikimedia.org/wiki/File:Lichtsignale_Main-Weser-Bahn_Berkersheim.jpg) | MdE, CC BY-SA 3.0 de | main signal, shield, mast plate, foot |
| Signal | [Eggenstein Zs12](https://commons.wikimedia.org/wiki/File:Eggenstein_Zs12.jpg) | Ikar.us, CC BY 3.0 de | deep hoods, basket behind the shield, A-shaped foot |
| Signal | [Rotes Signal, Pankow-Heinersdorf](https://commons.wikimedia.org/wiki/File:Rotes_Signal_-_Pankow-Heinersdorf.jpg) | Geoprofi Lars, CC BY-SA 4.0 | the lit lamp by day |
| Signal | [New Ks lineside signal near Zeppelinheim station](https://commons.wikimedia.org/wiki/File:New_Ks_lineside_signal_near_Zeppelinheim_station.jpg) | Bigbug21, CC BY-SA 4.0 | Ks signal |
| Signal | [Ks-Signal dunkel](https://commons.wikimedia.org/wiki/File:Ks-Signal_dunkel.jpg) | S. Terfloth, CC BY-SA 2.0 de | where the lamps of the shield are |
| Signal | [Leipzig Hbf, Lichtsperrsignal](https://commons.wikimedia.org/wiki/File:I20_039_Bf_Leipzig_Hbf,_Lichtsperrsignal_52L_0015Y.jpg) | Falk2, CC BY-SA 4.0 | dwarf signal |
| Platform roof | [Langen Bahnsteigdach Detail](https://commons.wikimedia.org/wiki/File:Langen_Bahnsteigdach_Detail.jpg) | E-W, CC BY-SA 3.0 | posts and beams |
| Platform roof | [Seesen Bahnsteigdach](https://commons.wikimedia.org/wiki/File:Seesen_Bahnsteigdach_07_2025.jpg) | ZornigeAmeise2017, CC BY-SA 4.0 | posts in the middle, edge of the roof |
| Birch | [Birke Saar](https://commons.wikimedia.org/wiki/File:20120914Birke_Saar2.jpg) | AnRo0002, CC0 | crown and hanging twigs |
| Birch | [Birke Kappel](https://commons.wikimedia.org/wiki/File:Birke_Kappel_ND_83150680079.JPG) | Thiotrix, CC BY-SA 4.0 | an old, broad tree |
| Birch | [Höltigbaum Birke](https://commons.wikimedia.org/wiki/File:H%C3%B6ltigbaum_Birke.jpg) | An-d, CC BY-SA 3.0 | several trunks |
| Oak | [Stieleiche Kleinkoschen](https://commons.wikimedia.org/wiki/File:Naturdenkmal_stieleiche_kleinkoschen_2018-05-10_(3).jpg) | Z thomas, CC BY-SA 4.0 | broad crown, thick branches |
| Pine | [Waldkiefer](https://commons.wikimedia.org/wiki/File:2007_Waldkiefer_3407.jpg) | NobbiP, CC BY-SA 3.0 | orange bark at the top, crown only at the top |
| Spruce | [Picea abies](https://commons.wikimedia.org/wiki/File:Starr-141106-5355-Picea_abies-habit-8500_Ft_Grove_HNP-Maui_(25248741965).jpg) | Forest and Kim Starr, CC BY 3.0 us | hanging twigs, straight tip |

There was no good photo for maple, hazel, shelter, bench and tunnel portal; those are estimates.

## Dimensions

Everything without a source is estimated from the photos.

| Part | Value | Source |
|------|-------|--------|
| Rail 60E2 | 172 mm high, foot 150 mm, head 72 mm, web 16.5 mm | EN 13674-1, from memory; not checked against the text |
| Sleeper B 70 | 2600 mm long, 300 mm wide at the base; 210 mm high at the end, 214 mm at the rail, 175 mm in the middle | [drawing](https://www.themos-sa.gr/b70.pdf) |
| Distance of the sleepers | 600 mm | usual for main lines, estimate |
| Wooden sleeper | 2600 x 260 x 160 mm | estimate |
| Line at the platform edge | 100 mm wide, directly at the edge | photo of Praest, width estimated |
| Second line | 0.9 m from the edge, 120 mm wide | photo of Praest, estimate |
| Edge stones | 1.0 x 0.4 x 0.16 m, 70 mm over the wall | estimate |
| Masts | 8 m above the rails | estimate |
| Wire | contact wire 12 mm, carrying wire 9 mm across, droppers 5 mm | estimate |
| Signal lenses | 136 and 70 mm | [Ks-Signalsystem](https://de.wikipedia.org/wiki/Ks-Signalsystem); assumed to be the same for older signals |
| Signal shield | 600 x 1530 mm | [model railway forum](https://www.stummiforum.de/t133826f21-Abmessungen-Lichtsignale.html), so an estimate |
| Trees | 8 to 25 m high, bushes 3 to 6 m; trunks 0.15 to 1 m across | estimate |
| Platform roof | a post every 15 m, 0.25 m thick | estimate |
| Share of wooden sleepers | 8 % of the main tracks, 45 % of the sidings | estimate |

## Where dirt and rust sit

- Rails: polished on top, dark brown everywhere else, never bright orange. The clamps are browner than the sleepers.
- Ballast: brown beside and between the rails from brake dust and rust, grey between the tracks, green at the edges.
- Sleepers: dust in the middle, moss at the ends.
- Platforms: moss in the joints, more dirt near the edge, black runs on the wall below every joint, brown dust at its foot, a
  lighter path where people walk, chewing gum, stones that were replaced.
- Masts and signals: runs of rust below bolts and edges, chips at the edges first, dirt and dust near the ground. Colours that
  look at the sun fade.
- Foundations: runs of rust below the mast, moss on the north side.
- Birches: white bark with dark marks, black and cracked at the foot.

## Materials

`game/shaders/weathering.gdshaderinc` holds what all share. The textures of all materials are two stacks: colour (sRGB) and
surface (linear: normal X, normal Y, roughness). `tools/textures/pack.sh` makes them from the originals. One mesh can use all
materials, because every corner of a model says which one it has, how much it is an edge, how much rust runs from it and how
open it is to the sky. The colours of corners are sRGB, like those of textures.

All textures of a stack must have the same compressed format. For a tablet, Godot selects the block size of each texture from its
colors, and a gray texture gets larger blocks. Thus each `.import` file in `game/assets/materials` has the setting
`compress/high_quality_mode=1` (Max Quality). Without it, Godot cannot make the stack, and the world is magenta on an iPad. On a
computer, you do not see this error. `MaterialStackTests` makes sure that the setting is there.

Dirt, rust, moss and faded or chipped paint are calculated on top from noise and from the *condition* of the thing: a seed,
dirt, decay and shade, each from 0 to 1.

Two traps:

- Godot takes a `Color` for sRGB when it is handed to a shader as an instance parameter, and converts it. Numbers that are not
  colours have to be a `Vector4`.
- A shader that sets the position itself needs `skip_vertex_transform`, or the fog is calculated for the wrong place.

## The same place always looks the same

`core/Weltgleis.Core/Looks` decides what a thing looks like, without a random generator, the time or the order of loading:

- Things on the map with an id, and stations with their name, get their numbers from that.
- Everything else uses its latitude and longitude. The numbers come from smooth noise on the globe, so a rounding difference of
  a centimetre hardly changes them, and every value is equally common.
- Textures are laid out in metres on the globe, repeating every 256 m, so the origin of the route does not matter.
- `Variation.PickApart` keeps equal variants from standing next to each other.

Every station has a character: tidy (25 %), normal (55 %) or run down (20 %), with its own paving, colour and markings. The
shares are estimates. What is typical for a country is data in `content/looks`: pavings, lines and masts, with weights.

Trees stand on a grid on the globe, so they stay where they are if a route starts somewhere else or is driven the other way round.
The numbers on the plates of the masts are made up from the place of the mast; the map does not know the real ones.

Textures are laid out with the east-west scale at the origin of the route, and that scale changes at every half degree of latitude.
Two routes with origins on different sides of such a line lay their textures differently. Trees, stations and masts are not
affected.

## Levels of detail

| Thing | Near | Medium | Far | Very far |
|-------|------|--------|-----|----------|
| Tree | 38 m | 105 m | 230 m | picture from eight sides, 2500 m |
| Bush | 18 m | 48 m | 110 m | picture, 900 m |
| Mast, arm and beam | 45 m | 150 m | as far as they are seen | |
| Signal | 32 m | 110 m | as far as it is seen | |
| Sleeper | 20 m | 100 m | painted on the ballast | |
| Loose stones | 17 m | | | |

These are the distances for "high". `Graphics.Coarseness` divides them: low 2.6, medium 1.6, ultra 0.65. With "low" the finest
models are never loaded, not even right in front of the camera. A long lens moves the levels away, as it brings things closer.

`LodField` sorts the things near the camera into one MultiMesh for each model and level. The shader fades each thing on its own
over 14 % of the distance: both levels use the same pattern of dots, and each has those that the other leaves out. This depends
only on the distance, so nothing jumps back and forth. The shadow comes from the next simpler level.

All levels of a tree come from the same calculated tree. The pictures for the far level are taken in the game; repeat this after
every change to the trees:

    godot-mono --path game -- --bake-trees

## Settings

The page "Settings" in the main menu, `GraphicsSettings` in the core. They are stored in `graphics.json` in the user folder and
taken over when a route is opened; the game does not have to be started again. `--graphics simple` (or low, medium, high, ultra,
cinematic, or a file) replaces them for one start.

- *Level*: Simple is the look without textures from before these models. Low to Ultra use them with more and more effort. Cinematic adds the [newer effects](#newer-effects).
- *What looks real*: sky and light, ground, trees, track, overhead line, signals, platforms, houses, and dirt on trains ([train-format.md](train-format.md#dirt-and-wear)). Each on its own, so
  Simple with only the trees works as well.
- *Realism*: five steps on top of any level, see [realism.md](realism.md). `--realism light` (or off, medium, high, extreme) replaces it for one start.
- *How much effort*: models, textures, view distance, number of trees and bushes, shadows, shade in corners, smooth edges, VSync.
  Fewer trees always means that the same ones are missing (`Plant.Rank`); the others stay where they are.

Signals are seen equally far on every level. Nothing here changes how a train drives. What a level does not need is not in video
memory, also after a change.

Measured on an RTX 2060 at 1920 x 1080 without VSync. Frames for each second, video memory in the last column. The numbers
differ by about 15 % from run to run.

| Level | Big station | Line in town | Wood | Open line | Triangles, station | Memory, station |
|-------|-------------|--------------|------|-----------|--------------------|-----------------|
| Simple | 337 | 370 | 324 | 364 | 2.1 M | 298 MB |
| Low | 234 | 320 | 255 | 340 | 1.9 M | 381 MB |
| Medium | 142 | 165 or more | 131 | 196 | 4.1 M | 534 MB |
| High | 77 | 94 | 69 | 111 | 5.9 M | 701 MB |
| Ultra | 49 | 63 | 40 | 78 | 9.9 M | 956 MB |

The largest station so far, in Cologne, runs with 62 to 77 on high and opens 3 seconds later than with the look before (16
instead of 13 seconds). Ultra is for faster cards.

### Newer effects

They come on top of everything above. Each is a setting of its own and is off in the levels up to Ultra, which look and cost the
same as before there were any. *Cinematic* is Ultra with all of them but motion blur, which is off until the player wants it.

| Setting | What it does | How |
|---------|--------------|-----|
| Relief | joints of bricks, tiles, stones and plaster, grass and stones seen from further away | normals in the shaders, `RELIEF` |
| Gloss | clean and polished places shine, dusty ones do not | the roughness of the textures where there was one number for everything, `GLOSS` |
| Fine shade in corners | darker below platforms, trains and trees; with reflected light, surfaces also light up what is beside them | SSAO in full size, SSIL |
| Sky | the same sky with four times the pixels, clear, evening, overcast | photographs, the sun stands where the picture has it |
| Soft shadows | sharp at the foot of a mast, softer the further the shadow falls | a wider sun and the better filters of the engine |
| Reflections | water mirrors what stands around it; or everything smooth does | a second camera below the water (`WaterMirror`); screen space reflections for the rest |
| Light through leaves and grass | crowns and meadows glow against the sun | a light function in the shaders, `TRANSLUCENT` |
| Smoke, dust and sparks | soot while a diesel engine starts and hot air above it after that, brake dust, sparks at wheels and wire, what the wake whirls up | `TrainEffects`, `EngineExhaust` and `PantographArcs` in the core say how much, `TrainParticles` and `HeatHaze` draw it |
| Rays of light and haze | the sun draws rays between trees and under roofs | volumetric fog of the engine |
| Motion blur | above 120 km/h the landscape is blurred a little, never the train | a compositor effect (`MotionBlur`) that only knows the speed of the train; `Shutter` in the core says how far. Off in every level |
| Colours | looks for the finished picture | a cube of colours made by `ColourGrade` in the core |

`Materials` puts a `#define` in front of a shader for each effect that needs one. Without any of them the shader is the file as it is, so
the older levels cannot change by accident. Whoever changes a shader keeps new things inside `#ifdef`.

What they cost, in ms for each picture on an RTX 2060 at 1920 x 1080, each one alone on top of High. Three runs without any of them
differed by 0.2 ms, by the lake by 0.5 ms. The number in brackets is most likely such noise.

| Setting | Station | Wood | Lake | Cab |
|---------|---------|------|------|-----|
| *High as it is* | *11.7* | *13.8* | *7.0 to 7.5* | *12.0* |
| Relief | 0.1 | 0.1 | 0.3 | 0.1 |
| Gloss | 0 | 0 | 0 | 0 |
| Fine shade: fine | 0.7 | 0.8 | 0.6 | 0.7 |
| Fine shade: with reflected light | 2.0 | 1.8 | 1.0 | 3.2 |
| Sky: sharper | 0.3 | 0.3 | (1.1) | 0.1 |
| Soft shadows: low | 1.5 | 1.7 | 0.7 | 0.9 |
| Soft shadows: high | 3.7 | 6.0 | 2.3 | 3.7 |
| Reflections: water | 0.7 | 0.4 | 5.3 | 0.5 |
| Reflections: everything smooth | 1.4 | 1.2 | 5.4 | 1.5 |
| Light through leaves | 0.8 | 1.1 | 0.9 | 0 |
| Rays of light: low | 0.4 | 0.5 | 0.2 | 0.4 |
| Rays of light: high | 1.4 | 1.5 | 1.1 | 1.3 |
| Colours | 0 | 0.1 | 0 | 0 |

Motion blur costs 0.9 ms in the cab and 1.6 ms beside the train at 160 km/h, and nothing up to 120 km/h.
Smoke, dust and sparks cost 0.2 ms (few) to 0.5 ms (many), measured beside a diesel locomotive at full power while it still smoked all the
time. The hot air above it costs 0.4 ms while it is in the picture, and nothing otherwise. The mirror also works while houses hide the
water, since only the direction and the distance decide.

The levels in ms, and the most video memory at any of these places:

| Level | Station | Wood | Town | Lake | Rhine | Cab | Beside the train | Memory |
|-------|---------|------|------|------|-------|-----|------------------|--------|
| High | 11.7 | 13.9 | 12.0 | 7.6 | 5.0 | 12.1 | 12.7 | 1.5 GB |
| High with the cheaper ones | 13.7 | 16.3 | 14.8 | 9.2 | 6.5 | 13.7 | 14.6 | 1.6 GB |
| Ultra | 18.4 | 23.1 | 17.2 | 10.5 | 7.3 | 18.7 | 19.9 | 1.8 GB |
| Cinematic | 34.3 | 41.6 | 35.7 | 24.3 | 17.0 | 32.7 | 36.7 | 2.1 GB |

The numbers in the town depend on the processor and grow by a few ms as soon as other programs work. Those of Cinematic were
measured while motion blur was part of it, which cost 2 ms.

So Cinematic runs with 24 to 59 frames for each second on this card. It fits in 6 GB easily, but it is meant for faster cards and for
pictures. "The cheaper ones" are relief, gloss, fine shade, the sharper sky, low soft shadows, light through leaves, many particles and low
rays of light. With them this card still reaches 60 frames for each second at all of these places.

Why it is done like this:

- **Subsurface scattering** of the engine blurs the light on a surface that lies in the picture, which is made for skin. Leaves are thin, so
  here the light that falls on the back comes through, coloured by the leaf, and most of it goes on in the direction of the sun.
- **Reflections**: the engine has no planar reflection. Screen space reflections only know what is in the picture already, and on a river
  the bank and the bridge above it often are not. The second camera draws no shadows, and nothing at all while no water lies in the view.
- **Motion blur** works out the way of each pixel from the speed of the train and the place that the pixel shows. It does not use the motion
  vectors of the engine or the last picture, so turning the view blurs nothing, and a picture that comes late or a world that is moved back
  cannot smear anything. Up to 120 km/h (`Shutter.From`) there is none, from there it grows until 200 km/h. Pixels of the train are found by
  the box around each vehicle and left as they are. It runs before glass, writing and smoke are drawn, so these stay sharp as well.
  The motion vectors are no use here: when a node is removed, as happens with scenery all the time, the engine updates everything that has
  moved at once, and in the next picture it takes the train for something that stands still. Then the whole cab was smeared for a moment.
- **Arcs at the wire** are rare, as in reality. On a line for 250 km/h about 6 of at least 10 ms were measured on 120 km, so one in five minutes
  (source in `PantographArcs`). With less speed or current there are fewer: about one in four minutes for a locomotive at full power and 200 km/h,
  one in half an hour for a train that keeps 140 km/h, none while it coasts or stands. They are weak flickers of one or two pictures. A bright one
  burns only where the wire ends while the motors still work. A second pantograph has twice as many, which is an estimate. Frost, which makes by far
  the most in reality, needs weather first, and raising and lowering needs a pantograph that the driver can move.
- **Diesel exhaust**: modern engines do not smoke. `EngineExhaust` gives one puff of soot for a second when the key starts the engines, which is gone
  after about three seconds, and a faint hint when the power jumps. Otherwise the air above the exhaust only shimmers: more at full power than at idle,
  less the faster the train runs, because the wind mixes it with cold air, and nothing from 120 km/h on. `haze.gdshader` is one card that shifts the picture behind it by a
  few pixels. It never takes up what stands in front of it, is not shown from the cab, fades until 140 m and needs Forward+. It is drawn before the
  other transparent things, because the picture that it reads has no wires and no glass in it yet; they would vanish behind it otherwise.
- No model says yet where its exhaust is, so smoke and hot air leave in the middle of the roof. The pantograph is found by its height.

Reflections, rays of light, reflected light and motion blur need the renderer Forward+. Elsewhere the game leaves them out; tried with
the renderer "Mobile", where Cinematic runs without them. With the renderer "Compatibility" Ultra crashes,
and did so before there were newer effects; it lacks a function that the leaves use.

To compare two versions pixel by pixel, `--still` stops the wind and the train and throws the same wear every time:

    godot-mono --path game --disable-vsync --resolution 1920x1080 -- --route ID --graphics ultra --views "a:6500,3,3,20,0;b:cab;c:chase,40,12,30" --shots DIR --still

Two runs of the same version then give the same picture, except for the clock in the cab. `--at`, `--speed`, `--turn`, `--lever` and `--brake` make a
train drive for pictures of smoke, sparks and motion.

## Not good yet

- Houses are still blocks; plaster, brick, windows and tiles are drawn on by the shader.
- There is no robinia, and trees in the medium distance look a little coarse.
- In the editor, signs, lamps, clocks and roofs are still simple shapes with a texture. So are the barriers at level crossings.
- Barriers, tunnel portals and road bridges have no model of their own.
- With "low", trees show large leaves close to the track, and distant woods look paler than near ones.
- Paths that overlap on the map overlap in the game.
- Many dimensions are estimates, see above.
