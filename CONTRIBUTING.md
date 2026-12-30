# Contributing

## Language

Everything in this repository is written in English: code, comments, file names, commit messages,
issues, pull requests, documentation and in-game source strings.

## Workflow

1. Create a branch from `main`.
2. Add or update tests for what you change.
3. Run `dotnet test Weltgleis.slnx` and `dotnet format Weltgleis.slnx`.
4. Open a pull request. CI must be green.

## Code

- `core/` must not depend on Godot.
- Use SI units in the simulation (metres, seconds, kilograms, newtons, pascals).
  Convert only for display, and put the unit in the name where it is not SI (`speedKmh`).

## Stations and landscape

These do not belong here but in [weltgleis-world](https://github.com/LetsPlaySimi/weltgleis-world). The easiest way is the
[editor](docs/editor.md) in the game.

## Assets

Binary assets use [Git LFS](https://git-lfs.com). Run `git lfs install` once before adding any.
List every asset in [content/CREDITS.md](content/CREDITS.md).

By contributing you agree that your code is published under GPL-3.0-only and your assets under
the license listed for them.
