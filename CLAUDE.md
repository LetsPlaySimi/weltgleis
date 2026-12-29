# Weltgleis

Open source train simulator: Godot 4.8 (.NET) with a plain C# core. See docs/architecture.md.

## Rules

- Everything in the repository is in English.
- `core/` never references Godot. New logic goes there, with tests.
- SI units in the simulation; convert only for display.
- Every cab control and displayed value goes through the variable registry (once it exists).
- Nothing country-specific is hard-coded in the core.
- Assets need a CC0, CC BY or CC BY-SA license and an entry in content/CREDITS.md.
- Physics values need a source in a comment or in docs/; mark estimates as estimates.

## Commands

On NixOS, prefix with `nix develop -c`.

- Test: `dotnet test Weltgleis.slnx`
- Format: `dotnet format Weltgleis.slnx`
- Run headless: `godot-mono --headless --path game --quit-after 3`
