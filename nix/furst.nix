{ lib, stdenv, buildDotnetModule, dotnetCorePackages, binutils, furstc, src, version }:

buildDotnetModule {
  pname = "furst";
  inherit version src;

  projectFile = "frontend/src/furst/Furst.Cli.fsproj";
  nugetDeps = ./deps.json;

  dotnet-sdk = dotnetCorePackages.sdk_10_0;
  dotnet-runtime = dotnetCorePackages.runtime_10_0;

  dotnetFlags = [ "-p:PublishSingleFile=false" ];
  executables = [ "furst" ];

  makeWrapperArgs = [ "--prefix" "PATH" ":" (lib.makeBinPath [ furstc binutils stdenv.cc ]) ];

  meta = {
    description = "Furst programming language CLI (new, build, run, check)";
    mainProgram = "furst";
    platforms = lib.platforms.linux;
    license = with lib.licenses; [ mit asl20 ];
  };
}
