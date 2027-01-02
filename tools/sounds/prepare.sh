#!/usr/bin/env bash
# Makes the sounds of the game and of the vehicles from real recordings. They are only cut, filtered, evened out and joined: no sound is
# made by the computer. Sources and licences are in the files sounds.json and in content/CREDITS.md. What is done is in docs/sound.md.
#
# Usage: tools/sounds/prepare.sh RECORDINGS game            into game/assets/sounds
#        tools/sounds/prepare.sh RECORDINGS protection     the warning tones, into the same folder
#        tools/sounds/prepare.sh RECORDINGS class-193 DIR   into a folder of a vehicle in weltgleis-trains, such as vehicles/class-193
#   RECORDINGS has the originals under the names that the scripts give, in any folder below it.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
from="$(realpath "$1")"
what="$2"
case "$what" in
  game) script="$here/prepare.py"; to="$here/../../game/assets/sounds" ;;
  protection) script="$here/protection.py"; to="$here/../../game/assets/sounds" ;;
  class-193) script="$here/class_193.py"; to="$(realpath "$3")" ;;
  *) echo "Unknown: $what" >&2; exit 2 ;;
esac
exec nix shell --impure --expr 'with (builtins.getFlake "nixpkgs").legacyPackages.${builtins.currentSystem}; [ (python3.withPackages (p: [ p.numpy p.scipy ])) ffmpeg-headless ]' \
  -c python3 "$script" "$from" "$to"
