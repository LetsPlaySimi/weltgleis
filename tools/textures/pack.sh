#!/usr/bin/env bash
# Makes the textures in game/assets/materials from the originals of ambientCG and Poly Haven, all CC0.
# Each material gets NAME_color.jpg (sRGB) and NAME_surface.jpg (linear: normal X, normal Y, roughness).
# The grey ones are close to neutral, because the game gives them their colour.
#
# Usage: tools/textures/pack.sh DIRECTORY
#   DIRECTORY has one folder for each original (Gravel022, sakura_bark, ...) with the 1K JPG files in it.
# Needs ImageMagick 7 and Perl: nix shell nixpkgs#imagemagick
set -euo pipefail
from="$1"
to="$(cd "$(dirname "$0")/../../game/assets/materials" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
size=1024
jpg=(-sampling-factor 4:4:4 -quality 90 -strip)

find_map() { find "$from/$1" -maxdepth 1 -type f \( -name "*_$2.jpg" -o -name "*-$2.jpg" \) | head -1; }

# pack NAME ORIGINAL TILES [options for the colour ...]; TILES repeats originals that are not square.
pack() {
  local name="$1" original="$2" tiles="$3"; shift 3
  local colour normal rough
  colour="$(find_map "$original" Color)"; [ -n "$colour" ] || colour="$(find_map "$original" Diffuse)"
  normal="$(find_map "$original" NormalGL)"; [ -n "$normal" ] || normal="$(find_map "$original" nor_gl)"
  rough="$(find_map "$original" Roughness)"; [ -n "$rough" ] || rough="$(find_map "$original" Rough)"
  local cell="$((size / ${tiles%x*}))x$((size / ${tiles#*x}))!"
  square() { # input output
    magick "$1" -resize "$cell" -write mpr:cell +delete -size "${size}x${size}" tile:mpr:cell "$2"
  }
  local gaps; gaps="$(find_map "$original" AmbientOcclusion)"
  square "$colour" "$work/c.png"; square "$normal" "$work/n.png"; square "$rough" "$work/r.png"
  # What lies deep is darker. It is part of the colour, so that it costs nothing in the game.
  if [ -n "$gaps" ]; then
    square "$gaps" "$work/g.png"
    magick "$work/c.png" \( "$work/g.png" -colorspace Gray -level 25%,95% \) -compose Multiply -composite "$work/c.png"
  fi
  magick "$work/c.png" -colorspace sRGB -type TrueColor "$@" "${jpg[@]}" "$to/${name}_color.jpg"
  magick \( "$work/n.png" -set colorspace sRGB -channel R -separate +channel \) \
         \( "$work/n.png" -set colorspace sRGB -channel G -separate +channel \) \
         \( "$work/r.png" -set colorspace Gray -colorspace Gray \) \
         -set colorspace sRGB -combine "${jpg[@]}" "$to/${name}_surface.jpg"
}

pack ballast     Gravel022      1x1 -modulate 100,45
pack concrete    Concrete034    1x2 -level 12%,96%
pack rust        Rust007        1x1
pack rust_dark   rust_coarse_01 1x1 -modulate 105,80
pack asphalt     Asphalt031     1x1
pack wood        Wood049        1x1 -modulate 100,70
pack bark_rough  Bark001        2x1 -modulate 100,60
pack bark_smooth sakura_bark    1x1 -modulate 100,0 -normalize -sigmoidal-contrast 4x45%
pack grass       Grass004       1x1

# The ground of the higher steps of realism. How high a place lies is stored instead of how rough it is, so that grass, soil and leaves
# can push through each other.
ground() { # NAME ORIGINAL [options for the colour ...]
  local name="$1" original="$2"; shift 2
  pack "$name" "$original" 1x1 "$@"
  magick "$to/${name}_surface.jpg" \( "$(find_map "$original" Displacement)" -resize "${size}x${size}!" -colorspace Gray -normalize \) \
         -set colorspace sRGB -compose CopyBlue -composite "${jpg[@]}" "$work/high.jpg"
  cp "$work/high.jpg" "$to/${name}_surface.jpg"
}
ground turf      Grass001
ground soil      Ground067
ground litter    ScatteredLeaves009 -modulate 78,72

# ---- Made from noise. All of it wraps around at the edges.

# soft SEED BLUR FILE: smooth noise with even contrast
soft() { magick -seed "$1" -size "${3}x${3}" xc:gray50 +noise Random -colorspace Gray -virtual-pixel tile -blur "0x$2" -auto-level "$4"; }

# From a height picture to the red and green of a normal map.
slopes() { # height strength x y
  magick "$1" -colorspace Gray -virtual-pixel tile -define convolve:scale="$2" -define convolve:bias=50% -morphology Convolve '3x3: -1,0,1 -2,0,2 -1,0,1' -clamp "$3"
  magick "$1" -colorspace Gray -virtual-pixel tile -define convolve:scale="$2" -define convolve:bias=50% -morphology Convolve '3x3: 1,2,1 0,0,0 -1,-2,-1' -clamp "$4"
}

# Hot-dip galvanising: flat crystals, each with its own shade.
perl -e 'srand 11; for (1..900) { my ($x,$y,$g)=(rand 1024, rand 1024, int(150+rand 70)); for my $i (-1..1) { for my $j (-1..1) { my ($u,$v)=($x+1024*$i,$y+1024*$j); next if $u<-120||$v<-120||$u>1144||$v>1144; printf "%d,%d gray(%d) ", $u, $v, $g } } }' > "$work/points"
magick -size ${size}x${size} xc: -sparse-color Voronoi "@$work/points" -colorspace Gray -virtual-pixel tile -blur 0x0.8 "$work/cells.png"
soft 21 1.2 $size "$work/fine.png"; soft 22 24 $size "$work/cloud.png"
magick "$work/cells.png" \( "$work/fine.png" -level -120%,220% \) -compose Overlay -composite \( "$work/cloud.png" -level -60%,160% \) -compose Overlay -composite -colorspace sRGB -type TrueColor "${jpg[@]}" "$to/zinc_color.jpg"
slopes "$work/fine.png" 0.10 "$work/x.png" "$work/y.png"
magick "$work/x.png" "$work/y.png" \( "$work/cells.png" -level 0,100% +level 38%,62% \) -set colorspace sRGB -combine "${jpg[@]}" "$to/zinc_surface.jpg"

# Paint: almost even, with the texture of a brush or roller.
soft 31 2.5 $size "$work/peel.png"; soft 32 40 $size "$work/cloud.png"
magick "$work/cloud.png" +level 80%,97% \( "$work/peel.png" -level -300%,400% \) -compose Overlay -composite -colorspace sRGB -type TrueColor "${jpg[@]}" "$to/paint_color.jpg"
slopes "$work/peel.png" 0.35 "$work/x.png" "$work/y.png"
magick "$work/x.png" "$work/y.png" \( "$work/cloud.png" +level 36%,58% \) -set colorspace sRGB -combine "${jpg[@]}" "$to/paint_surface.jpg"

# Four kinds of noise for the weathering: clouds, patches, cracks and grain.
n=512
for b in 40 18 8 3; do soft $((40 + b)) $b $n "$work/s$b.png"; done
magick "$work/s40.png" "$work/s18.png" "$work/s8.png" "$work/s3.png" -poly "0.42,1 0.28,1 0.18,1 0.12,1" -auto-level -equalize "$work/clouds.png"
soft 51 5 $n "$work/a.png"; soft 52 2 $n "$work/b.png"; soft 53 0.8 $n "$work/c.png"
magick "$work/a.png" "$work/b.png" "$work/c.png" -poly "0.5,1 0.3,1 0.2,1" -auto-level -equalize "$work/patches.png"
soft 61 7 $n "$work/ridge.png"
magick "$work/ridge.png" -solarize 50% -level 0,50% "$work/cracks.png"
soft 71 0.6 $n "$work/grain.png"; magick "$work/grain.png" -equalize "$work/grain.png"
magick "$work/clouds.png" "$work/patches.png" "$work/cracks.png" "$work/grain.png" -set colorspace sRGB -channel RGBA -combine -strip "$to/noise.png"
