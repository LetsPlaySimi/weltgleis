#!/usr/bin/env bash
# Run from data/: samples GLO-30 and the official 1 m terrain models at every route point.
# Usage: fetch-heights.sh <route> <nrw|rp>
set -euo pipefail
route=$1; state=$2; dir=work/$route; agent=rail-elevation-test/0.1
mkdir -p dem/$state

case $state in
  nrw) base=https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff
       curl -sSf -A $agent "$base/index.json" | grep -o 'dgm1_32_[0-9_]*_nw_[0-9]*\.tif' > dem/$state/index.txt ;;
  rp)  base=https://geobasis-rlp.de/data/dgm1/current/tif
       curl -sSf -A $agent "$base/" | grep -o 'href="dgm1_32_[0-9_]*_rp_[0-9]*\.tif"' | cut -d'"' -f2 > dem/$state/index.txt ;;
esac

# Points in UTM 32N, and the 1 km tiles they fall into
gdaltransform -s_srs EPSG:4326 -t_srs EPSG:25832 -output_xy < $dir/points.txt > $dir/points-utm.txt
tiles=()
for key in $(awk '{printf "%d_%d\n", $1/1000, $2/1000}' $dir/points-utm.txt | sort -u); do
  name=$(grep -m1 "^dgm1_32_${key}_1_" dem/$state/index.txt)
  [[ -f dem/$state/$name ]] || curl -sSf -A $agent -o dem/$state/$name "$base/$name"
  tiles+=(dem/$state/$name)
done
gdalbuildvrt -q -overwrite $dir/dgm1.vrt "${tiles[@]}"
gdallocationinfo -valonly -r bilinear -l_srs EPSG:25832 $dir/dgm1.vrt < $dir/points-utm.txt > $dir/dgm1.txt

# Copernicus GLO-30: only the needed blocks are read from the public cloud bucket
glo=()
for cell in $(awk '{printf "N%02d_00_E%03d\n", $2, $1}' $dir/points.txt | sort -u); do
  n=Copernicus_DSM_COG_10_${cell}_00_DEM
  glo+=(/vsicurl/https://copernicus-dem-30m.s3.amazonaws.com/$n/$n.tif)
done
gdalbuildvrt -q -overwrite $dir/glo30.vrt "${glo[@]}"
gdallocationinfo -valonly -r bilinear -wgs84 $dir/glo30.vrt < $dir/points.txt > $dir/glo30.txt

echo "$route: ${#tiles[@]} tiles, $(wc -l < $dir/dgm1.txt) dgm1, $(wc -l < $dir/glo30.txt) glo30 values"
