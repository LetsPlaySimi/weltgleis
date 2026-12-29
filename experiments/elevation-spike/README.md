# Spike: track height profiles from open elevation data

Throwaway code to answer one question: can we derive believable gradients for a railway line?
It is not part of the solution and has no tests. Run everything from the repository root.

## Method

1. Route: shortest path over OpenStreetMap ways of one line number, sampled every 10 m.
2. Heights: Copernicus GLO-30 (30 m surface model) and the official 1 m terrain model (DGM1).
3. Bridges and tunnels, widened by 30 m, get no weight.
4. Smoothing: Whittaker smoother (second difference penalty), optionally downweighting outliers.
5. Reference: DGM1 smoothed over about 300 m. It is derived data, not surveyed track gradients.

## Results (December 2026)

| | Mönchengladbach–Rheydt (3.3 km) | Rhine line section (12.9 km) |
|---|---|---|
| Steepest gradient, reference (DGM1) | 9.2 ‰ | 6.5 ‰ |
| Steepest gradient, GLO-30 unprocessed | 92 ‰ | 586 ‰ |
| GLO-30 smoothed 2400 m, outlier-resistant: steepest | 5.5 ‰ | 9.8 ‰ |
| same: gradient error (RMS over 100 m windows) | 3.9 ‰ | 3.8 ‰ |
| same: largest height error | 4.6 m | 10.0 m |
| Length with a speed limit in OSM | 90 % | 99 % |
| Signals on the sampled track | 9 | 36 |

## Conclusions

- With a 1 m terrain model the profile is plausible. Use it wherever it is freely available.
- With GLO-30 alone a line is drivable after strong smoothing, but gradients are only approximate.
  The game should show the data quality of a route.
- The smoothing lengths were chosen while looking at these two routes; check them on more lines.
- Underpasses missing in OSM leave holes in DGM1, so the smoother must resist outliers.
- Completeness of signals was not compared against reality.

## Reproduce

```sh
# OSM extracts go to data/osm/{mg,rhine}.json (Overpass: ways railway=rail and railway nodes)
dotnet run --project experiments/elevation-spike -- extract data/osm/mg.json 2550 51.1965 6.4461 51.1685 6.4470 data/work/mg
dotnet run --project experiments/elevation-spike -- extract data/osm/rhine.json 2630 50.0585 7.7690 50.1500 7.7150 data/work/rhine
(cd data && nix shell nixpkgs#gdal -c ../experiments/elevation-spike/fetch-heights.sh mg nrw)
(cd data && nix shell nixpkgs#gdal -c ../experiments/elevation-spike/fetch-heights.sh rhine rp)
dotnet run --project experiments/elevation-spike -- analyze data/work/mg "Mönchengladbach-Rheydt"
```

Data: © OpenStreetMap contributors (ODbL); Geobasis NRW (dl-de/zero-2.0);
©GeoBasis-DE / LVermGeoRP (dl-de/by-2.0); Copernicus DEM © DLR e.V. 2010-2014 and
© Airbus Defence and Space GmbH 2014-2018, provided under COPERNICUS by the European Union and ESA.
