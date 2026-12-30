#!/usr/bin/env bash
# Makes the pictures of twigs for the trees: leaves from the scans of ambientCG (CC0), needles drawn. SPECIES_twigs.png has the colour
# and the outline, SPECIES_twigs_normal.png with a tilt for every single leaf. Four hanging twigs side by side.
#
# Usage: tools/textures/twigs.sh DIRECTORY     (the same directory as for pack.sh)
# Needs ImageMagick 7 and Perl: nix shell nixpkgs#imagemagick
set -euo pipefail
from="$1"
to="$(cd "$(dirname "$0")/../../game/assets" && pwd)/trees"
mkdir -p "$to"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# leaves SET COLUMNS ROWS WIDTH%: cuts the scans apart; a leaf points down, with its stalk at the top.
leaves() {
  local set="$1" columns="$2" rows="$3" narrow="$4" i=0 row column
  local colour="$from/$set/${set}_1K-JPG_Color.jpg" outline="$from/$set/${set}_1K-JPG_Opacity.jpg"
  magick "$colour" \( "$outline" -colorspace Gray \) -alpha off -compose CopyOpacity -composite "$work/set.png"
  local w=$((1024 / columns)) h=$((1024 / rows))
  for ((row = 0; row < rows; row++)); do for ((column = 0; column < columns; column++)); do
    magick "$work/set.png" -crop "${w}x${h}+$((column * w))+$((row * h))" +repage -trim +repage -flip -resize "${narrow}%x100%" "$work/leaf$i.png"
    i=$((i + 1))
  done; done
  echo "$i"
}

# twigs SPECIES LEAVES SEED LEAF_PIXELS PER_TWIG BRIGHTNESS,SATURATION,HUE
twigs() {
  local species="$1" count="$2" seed="$3" size="$4" amount="$5" tone="$6"
  perl -e '
    my ($count, $seed, $size, $amount, $work) = @ARGV;
    srand $seed;
    open my $colour, ">", "$work/colour.sh"; open my $normal, ">", "$work/normal.sh";
    my (@stems, @leaves);
    for my $twig (0..3) {
      my $x = 128 + 256 * $twig;
      # The stem hangs and swings a little; short side twigs leave it.
      my @main; my $lean = 0; my $px = $x + rand(60) - 30;
      for my $i (0..20) { push @main, [$px, 4 + $i * 47]; $lean = $lean * 0.7 + rand(16) - 8; $px += $lean; $px = $x - 60 if $px < $x - 60; $px = $x + 60 if $px > $x + 60; }
      push @stems, [\@main, 5];
      my @lines = (\@main);
      for my $s (1..9) {
        my $from = $main[2 + int rand 15]; my $side = $s % 2 ? 1 : -1; my @line = ([@$from]);
        my ($sx, $sy) = @$from; my $out = 16 + rand 10;
        for (1..6) { $sx += $side * $out; $out *= 0.68; $sy += 26 + rand 14; push @line, [$sx, $sy] if $sy < 985; }
        push @stems, [\@line, 2.5]; push @lines, \@line;
      }
      for my $n (1..$amount) {
        my $line = $lines[int rand @lines]; my $at = $line->[int rand @$line];
        my $scale = $size * (0.7 + rand 0.5) / 330;
        my $angle = (rand 130) - 65;
        push @leaves, [$at->[0] + rand(8) - 4, $at->[1] + rand(30) - 15, int rand $count, $scale, $angle, $twig];
      }
    }
    @leaves = sort { $a->[6] <=> $b->[6] } map { [@$_, rand] } @leaves;
    # Those in front cover those behind and are lighter.
    my $total = @leaves; my $i = 0;
    my $draw = join " ", map { my ($line, $w) = @$_; "-strokewidth $w -draw \"polyline " . join(" ", map { sprintf "%.1f,%.1f", @$_ } @$line) . "\"" } @stems;
    print $colour "magick -size 1024x1024 xc:none -fill none -stroke \"rgb(74,58,44)\" $draw miff:- > $work/c0.miff\n";
    print $normal "magick -size 1024x1024 xc:none -fill none -stroke \"rgb(128,128,255)\" $draw miff:- > $work/n0.miff\n";
    my ($c, $m) = ("", "");
    for my $l (@leaves) {
      my ($x, $y, $k, $scale, $angle, $twig) = @$l;
      my $light = 62 + 46 * $i / $total + rand 14; my $hue = 96 + rand 8; my $sat = 85 + rand 30;
      my ($nx, $ny) = (int(128 + 95 * (rand(2) - 1) * 0.9), int(128 + 95 * (rand(2) - 1) * 0.9));
      my $nz = int(128 + 127 * sqrt(1 - (($nx - 128) / 127) ** 2 - (($ny - 128) / 127) ** 2 > 0 ? 1 - (($nx - 128) / 127) ** 2 - (($ny - 128) / 127) ** 2 : 0));
      # The leaf hangs from the point where its stalk begins.
      my $place = sprintf "-virtual-pixel none +distort SRT \"%%[fx:w/2],0 %.4f %.1f %.1f,%.1f\"", $scale, $angle, $x, $y;
      $c .= " \\( $work/leaf$k.png -modulate " . sprintf("%.0f,%.0f,%.0f", $light, $sat, $hue) . " $place \\)";
      $m .= " \\( $work/leaf$k.png -channel RGB -fill \"rgb($nx,$ny,$nz)\" -colorize 100 +channel $place \\)";
      if (++$i % 60 == 0 || $i == $total) {
        for (["c", $colour, \$c], ["n", $normal, \$m]) { my ($p, $out, $list) = @$_; print $out "magick $work/${p}0.miff $$list -background none -flatten miff:- > $work/${p}1.miff && mv $work/${p}1.miff $work/${p}0.miff\n"; $$list = ""; }
      }
    }
  ' "$count" "$seed" "$size" "$amount" "$work"
  sed -i 's/%%\[/%[/g' "$work/colour.sh" "$work/normal.sh"
  bash "$work/colour.sh"; bash "$work/normal.sh"
  finish "$species" "$tone"
}

# finish SPECIES BRIGHTNESS,SATURATION,HUE
finish() {
  local species="$1" tone="$2"
  # Under the transparent parts lies the average colour, so that no dark fringe shows from afar.
  magick "$work/c0.miff" -modulate "$tone" "$work/c.png"
  local average; average="$(magick "$work/c.png" -background none -resize 1x1 -alpha off -format '%[pixel:p{0,0}]' info:)"
  magick "$work/c.png" \( +clone -background "$average" -alpha remove -alpha off \) \( "$work/c.png" -alpha extract \) -delete 0 -compose CopyOpacity -composite -strip "$to/${species}_twigs.png"
  magick "$work/n0.miff" -background "rgb(128,128,255)" -alpha remove -alpha off -strip "$to/${species}_twigs_normal.png"
}

# needles SPECIES SEED LENGTH SHOOTS SPREAD FROM COLOUR: twigs of conifers, drawn needle by needle.
#   LENGTH of a needle in pixels, SHOOTS on each twig, SPREAD in degrees from the shoot, FROM is the share of a shoot that is bare,
#   COLOUR is red,green,blue of an average needle.
needles() {
  local species="$1"; shift
  perl -e '
    my ($seed, $long, $shoots, $spread, $bare, $tone, $work) = @ARGV;
    srand $seed;
    my ($r, $g, $b) = split /,/, $tone;
    open my $colour, ">", "$work/colour.mvg"; open my $normal, ">", "$work/normal.mvg";
    my @lines; # points, thickness, whether it has needles
    for my $twig (0..3) {
      my $x = 128 + 256 * $twig; my $px = $x + rand(30) - 15; my $lean = 0; my @main;
      for my $i (0..24) { push @main, [$px, 4 + $i * 38]; $lean = $lean * 0.7 + rand(12) - 6; $px += $lean; $px = $x - 40 if $px < $x - 40; $px = $x + 40 if $px > $x + 40; }
      push @lines, [\@main, 5];
      for my $s (1..$shoots) {
        my $at = $main[1 + int(($s - rand 0.8) / $shoots * 21)]; my $side = $s % 2 ? 1 : -1; my @line = ([@$at]);
        my ($sx, $sy) = @$at; my $out = 17 + rand 7;
        for (1..6) { $sx += $side * $out; $out *= 0.8; $sy += 12 + rand 12; push @line, [$sx, $sy] if $sy < 1000 && abs($sx - $x) < 122 - $long / 2; }
        push @lines, [\@line, 3] if @line > 1;
      }
    }
    for my $l (@lines) {
      my ($points, $w) = @$l; my $p = join " ", map { sprintf "%.1f,%.1f", @$_ } @$points;
      print $colour "fill none stroke rgb(78,58,42) stroke-width $w polyline $p\n"; print $normal "fill none stroke rgb(128,128,255) stroke-width $w polyline $p\n";
    }
    my @needles;
    for my $l (@lines) {
      my @p = @{$l->[0]}; my ($tx, $ty) = (rand(1.2) - 0.6, rand(1.2) - 0.6);
      for my $i (1..$#p) {
        next if $i / $#p < $bare;
        my ($dx, $dy) = ($p[$i][0] - $p[$i-1][0], $p[$i][1] - $p[$i-1][1]); my $d = sqrt($dx * $dx + $dy * $dy) || 1; my $along = atan2($dy, $dx);
        for (my $t = 0; $t < $d; $t += 1.5) {
          my $side = rand() < 0.5 ? -1 : 1; my $a = $along + $side * ($spread * (0.35 + rand 0.8)) * 3.14159 / 180; my $n = $long * (0.7 + rand 0.45);
          my ($x0, $y0) = ($p[$i-1][0] + $dx * $t / $d, $p[$i-1][1] + $dy * $t / $d);
          push @needles, [$x0, $y0, $x0 + $n * cos $a, $y0 + $n * sin $a, $tx + rand(0.5) - 0.25, $ty + rand(0.5) - 0.25, rand];
        }
      }
    }
    @needles = sort { $a->[6] <=> $b->[6] } @needles; my $k = 0;
    for (@needles) {
      my ($x0, $y0, $x1, $y1, $nx, $ny) = @$_; my $light = 0.55 + 0.65 * $k++ / @needles + rand 0.2;
      printf $colour "stroke rgb(%d,%d,%d) stroke-width 2.6 line %.1f,%.1f %.1f,%.1f\n", $r * $light, $g * $light, $b * $light, $x0, $y0, $x1, $y1;
      my $nz = sqrt(1 - ($nx * $nx + $ny * $ny > 0.95 ? 0.95 : $nx * $nx + $ny * $ny));
      printf $normal "stroke rgb(%d,%d,%d) stroke-width 2.6 line %.1f,%.1f %.1f,%.1f\n", 128 + 120 * $nx, 128 + 120 * $ny, 128 + 127 * $nz, $x0, $y0, $x1, $y1;
    }
  ' "$@" "$work"
  magick -size 1024x1024 xc:none -draw "@$work/colour.mvg" "$work/c0.miff"
  magick -size 1024x1024 xc:none -draw "@$work/normal.mvg" "$work/n0.miff"
  finish "$species" 100,100,100
}

n="$(leaves LeafSet024 3 3 78)"
twigs birch "$n" 7 44 215 104,92,99
n="$(leaves LeafSet016 3 2 70)"
twigs oak "$n" 21 92 110 76,72,105
n="$(leaves LeafSet010 2 2 70)"
twigs maple "$n" 31 100 95 80,56,98
n="$(leaves LeafSet024 3 3 90)"
twigs hazel "$n" 41 84 110 92,86,99
needles spruce 51 19 17 62 0 66,92,52
needles pine 61 56 13 58 0.3 88,108,72
