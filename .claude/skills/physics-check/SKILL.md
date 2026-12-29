---
name: physics-check
description: Verify a change to the train physics in core/. Use after editing traction, adhesion, resistance, brake code or vehicle files.
---

1. Run `dotnet test Weltgleis.slnx` (on NixOS prefix with `nix develop -c`).
2. Every new or changed constant has a source in a comment or in docs/physics.md, or is marked as estimate or calibrated.
3. docs/physics.md still matches the code (values, formulas, simplifications).
4. A test compares the behaviour with a value that does not come from the code under test.
5. Never widen a tolerance or change a reference value just to make a test pass without saying so.
