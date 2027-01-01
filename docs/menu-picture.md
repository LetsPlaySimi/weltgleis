# The picture for the main menu

Five tracks come towards the camera, with a train on each: a class 245, a class 101, a Vectron, a double-deck train and
another Vectron. The menu shows it from `game/assets/menu/background.jpg`. The scene `game/scenes/MenuScene.tscn` takes it with the
current code of the game, so after a change of the graphics it only has to be run again.

## Take it again

The vehicles come from [weltgleis-trains](https://github.com/LetsPlaySimi/weltgleis-trains). Clone it beside this
repository, then, in the root of this one (on NixOS, prefix the commands with `nix develop -c`):

    dotnet build game/Weltgleis.csproj
    godot-mono --headless --path game --import
    godot-mono --path game --resolution 2560x1440 res://scenes/MenuScene.tscn -- --graphics ultra --realism extreme \
        --vehicles "$PWD/../weltgleis-trains/vehicles" --out "$PWD/menu.png"

Then put it into the game, with [ImageMagick](https://imagemagick.org):

    magick menu.png -quality 88 game/assets/menu/background.jpg

The command before that opens a window for a moment, so it needs a screen. `--graphics` takes a level or a settings file, and
`--realism` a step, as for the game. Give both paths in full.

## Change it

Which trains stand where is a table at the top of `game/scripts/MenuScene.cs`, and the camera is one line in `Run`. The
trees and the dirt on the trains are random, but the same every time.
