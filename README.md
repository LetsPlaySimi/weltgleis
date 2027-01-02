# Weltgleis

An open source train simulator that aims to let you drive real railway lines anywhere in the world,
generated on your own computer from open map data.

**Status: early groundwork.** Real lines up to 30 km can be made from a map of the world and driven with a box-shaped
test train.

## Goals

- Realistic driving and braking physics.
- Lines generated from OpenStreetMap, elevation models and land cover data.
  Germany comes first; the design works worldwide.
- Community packs to improve stations and lines by hand, made and downloaded inside the game.
- A local API for every value and control, for example to run a cab display on a tablet.
- Windows, Linux and macOS, and an experimental build [for the iPad](docs/ipad.md).

## Development

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and
[Godot 4.8, .NET edition](https://godotengine.org/download). With Nix on Linux, `nix develop` provides both.

```sh
dotnet test Weltgleis.slnx          # run the tests
dotnet build Weltgleis.slnx         # build everything
godot-mono --path game              # start the game (the binary may be called `godot`)
```

See [docs/architecture.md](docs/architecture.md) and [CONTRIBUTING.md](CONTRIBUTING.md).

## Building the world

Open "Scenery Editor" in the main menu to place buildings, platforms, signs and signals, shape the ground, plant trees or bring in own
models: see [docs/editor.md](docs/editor.md). What you share is collected in
[weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world), and the game downloads it by itself for everybody who
drives there.

## License

- Code: [GNU GPL, version 3 only](LICENSE).
- Models, textures and sounds in `content/`: [CC BY-SA 4.0](content/LICENSE),
  unless [content/CREDITS.md](content/CREDITS.md) states a different license.
- Libraries: [licenses/](licenses/README.md).

## Test drive

The game comes without any routes. In the main menu open "Route Downloads", click sections of the railway network and download
them. The "Route Creator" then makes a route from any station to any other over what you have downloaded; after that it is
under "Play". How that works and where it is rough is described in [docs/world.md](docs/world.md).

A route is real track from OpenStreetMap on real terrain, with catenary, bridges, walls, tunnels, water, level crossings
and signals. Woods, fields, parks, towns, roads and station platforms are where the map has them. "Settings" in the main menu
chooses how detailed all this looks, from plain colours to textured models, see [docs/models.md](docs/models.md#settings).
While driving, M opens the map, where a click sets another destination, and Esc leads back to the menu.

The signals (German H/V and Ks) work with a simple [block system](docs/signals.md): they clear for your route, go
back to stop behind you and announce each other. N holds the next one at stop.
With the [Sifa and the PZB](docs/train-protection.md) switched on in the settings, the train stops if you do not obey them.

Build once (and after changes), then start. On NixOS prefix both commands with `nix develop -c`.
After a fresh clone, run `godot-mono --headless --path game --import` first.

```sh
dotnet build game/Weltgleis.csproj
godot-mono --path game
```

"Train Downloads" in the main menu downloads locomotives and coaches, livery by livery, from
[weltgleis-trains](https://github.com/LetsPlaySimi/weltgleis-trains); "My Fleet" shows what you have. When the game starts, it brings these up to date in the background. After choosing a route you put your
train together on a track: click vehicles or drag them there, turn them around, change their livery. The front is on the left. V changes
the train while driving. Without any downloads there are a few plain test vehicles. How to bring in your own 3D models is described
in [docs/train-format.md](docs/train-format.md), and how to make levers, buttons and screens in a cab work in
[docs/cab-format.md](docs/cab-format.md). Sounds are in [docs/sound.md](docs/sound.md).

C changes to the cab. There the mouse drags the levers and presses the buttons, also those of the screens.

Options after `--`: `--lan` allows a tablet to connect (see [docs/api.md](docs/api.md)),
`--route my-rheydt-hauptbahnhof-aachen-hauptbahnhof` starts on a route you have made, without the menu; the names are in `routes/` in the
[user folder](docs/world.md#where-things-are-stored).
The keys are shown on screen. A gamepad works too: left stick for the combined lever, shoulder buttons for the
train brake, D-pad for AFB and direction, Y camera, A lever to zero, B emergency brake.
