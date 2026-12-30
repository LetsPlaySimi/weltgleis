# A real route for the tests

Mönchengladbach Hbf to Rheydt Hbf. The game does not come with it: it is only here so that tests and CI can open a real
line without downloading anything.

- Track, landscape: derived from OpenStreetMap, © OpenStreetMap contributors, under the
  [Open Database License](https://opendatacommons.org/licenses/odbl/1-0/).
- Heights and the `.terrain` file: terrain model DGM1 of Geobasis NRW,
  [dl-de/zero-2.0](https://www.govdata.de/dl-de/zero-2-0), resampled to 5 m.

To open it in the game, copy the files into `routes/` in the user folder (see [world.md](../../../docs/world.md#where-things-are-stored))
and start with `--route de-moenchengladbach-rheydt`.
