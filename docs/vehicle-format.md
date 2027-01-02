# Vehicle file format, version 1

The physics of one vehicle: a JSON file in `content/vehicles/`, or `physics.json` in a [vehicle to download](train-format.md). Comments are allowed, unknown fields are rejected.
All values are SI units (kg, m, N, W, m/s).

| Field | Meaning |
| --- | --- |
| `format` | Always 1 |
| `name` | Display name |
| `mass`, `length` | Length over buffers |
| `runningGear` | `bogieSpacing`, `axleSpacing`, `wheelDiameter` (two bogies, two axles each) |
| `rotatingMassFactor` | At least 1 |
| `resistance` | `a`, `b`, `c` of `F = a + b v + c v²` |
| `brakeWeight` | Braked weight in kg for the positions `g`, `p`, `r` |
| `parkingBrakeForce` | Optional |
| `hasWheelSlideProtection`, `hasWheelSlipProtection` | Optional, default false |
| `adhesionUtilisation` | Optional, default 1 |
| `cabs` | Ends it can be driven from: `none` (usual), `front` for a driving trailer, `both` |
| `maxSpeed` | Highest speed it may run at. Optional with a `drive`, which has its own |
| `doors` | Doors for passengers: `openTime`, `closeTime` in s. A downloaded coach without it gets 2.5 and 3 s. Games before this field refuse the file |
| `drive` | Only for powered vehicles: `maxTractiveForce`, `maxPower`, `maxDynamicBrakeForce`, `maxDynamicBrakePower`, `forceRampRate`, `maxSpeed`, and `needsCatenary` (optional, default true; false for a diesel) |

See `test-locomotive.json` for a complete example and [physics.md](physics.md) for how the values act.
