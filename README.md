# Weltgleis

An open source train simulator that aims to let you drive real railway lines anywhere in the world,
generated on your own computer from open map data.

**Status: early groundwork.** There is nothing to drive yet.

## Goals

- Realistic driving and braking physics.
- Lines generated from OpenStreetMap, elevation models and land cover data.
  Germany comes first; the design works worldwide.
- Community packs to improve stations and lines by hand.
- A local API for every value and control, for example to run a cab display on a tablet.
- Windows, Linux and macOS.

## Development

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and
[Godot 4.8, .NET edition](https://godotengine.org/download). With Nix on Linux, `nix develop` provides both.

```sh
dotnet test Weltgleis.slnx          # run the tests
dotnet build Weltgleis.slnx         # build everything
godot-mono --path game              # start the game (the binary may be called `godot`)
```

See [docs/architecture.md](docs/architecture.md) and [CONTRIBUTING.md](CONTRIBUTING.md).

## License

- Code: [GNU GPL, version 3 only](LICENSE).
- Models, textures and sounds in `content/`: [CC BY-SA 4.0](content/LICENSE),
  unless [content/CREDITS.md](content/CREDITS.md) states a different license.
