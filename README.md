# Furst

Functional first memory safe language based on LLVM.

## Writing Furst

### A new project

```bash
mkdir hello && cd hello
nix flake init -t github:no1melman/furst
nix develop                # or: direnv allow
furst new -n hello && cd hello
furst run
```

Or just the CLI: `nix shell github:no1melman/furst` (provides `furst`; `furstc`, `ar` and `cc` come with it).

### Neovim

`packages.<system>.furst-nvim` is a plugin with the tree-sitter parser, highlight queries, `*.fu` filetype
detection and indentation. It needs no nvim-treesitter. Add the flake as an input and the plugin to your config:

```nix
# flake inputs
furst.url = "github:no1melman/furst";   # or "git+file:///path/to/furst" while iterating locally

# home-manager
programs.neovim.plugins = [ inputs.furst.packages.${pkgs.system}.furst-nvim ];
# nixvim
programs.nixvim.extraPlugins = [ inputs.furst.packages.${pkgs.system}.furst-nvim ];
```

The grammar lives in `tree-sitter-furst/`; work on it in `nix develop .#treesitter` with
`./dev.sh ts-test` (corpus tests + parse `examples/`) and `./dev.sh ts-parse <file>`.

## Getting Started

### Nix (recommended)

Requires [Nix with flakes enabled](https://nixos.org/download).

```bash
# full environment (frontend + backend)
nix develop

# frontend only (F#/dotnet + protobuf)
nix develop .#frontend

# backend only (clang, cmake, LLVM, etc.)
nix develop .#backend
```

The **default** shell provides a `publish` command that builds everything into `build/`.

The **backend** shell provides helper commands: `configure`, `build`, `test`, `fmt`, `lint`, `clean`, `rebuild`, `cycle`, `gen-fixtures`, `preflight`. Run any shell to see usage.

### Legacy

```pwsh
./build.ps1
```

Pulls LLVM into `deps/` and runs cmake.

### Tooling

  - CMake
  - CCache
  - Ninja
  - Clang & Clangd
  - C++ 20

## License

Licensed under either of [Apache License, Version 2.0](LICENSE-APACHE) or [MIT license](LICENSE-MIT) at your option.

Unless you explicitly state otherwise, any contribution intentionally submitted for inclusion in Furst by you,
as defined in the Apache-2.0 license, shall be dual licensed as above, without any additional terms or conditions.
