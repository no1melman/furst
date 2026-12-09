{
  description = "A Furst project";

  inputs = {
    furst.url = "github:no1melman/furst";
    nixpkgs.follows = "furst/nixpkgs";
  };

  outputs = { nixpkgs, furst, ... }:
    let
      systems = [ "x86_64-linux" "aarch64-linux" ];
      forAllSystems = f: nixpkgs.lib.genAttrs systems (system: f system nixpkgs.legacyPackages.${system});
    in
    {
      devShells = forAllSystems (system: pkgs: {
        default = pkgs.mkShell {
          packages = [ furst.packages.${system}.furst ];
        };
      });
    };
}
