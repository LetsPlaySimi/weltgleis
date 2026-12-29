{
  description = "Weltgleis - open source train simulator";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs = { self, nixpkgs }:
    let
      systems = [ "x86_64-linux" "aarch64-linux" ];
      forAllSystems = f: nixpkgs.lib.genAttrs systems (system: f nixpkgs.legacyPackages.${system});
    in {
      devShells = forAllSystems (pkgs: {
        default = pkgs.mkShell {
          packages = [
            pkgs.godotPackages_4_8.godot-mono
            pkgs.dotnet-sdk_10
            pkgs.git-lfs
          ];
          DOTNET_CLI_TELEMETRY_OPTOUT = "1";
        };
      });
    };
}
