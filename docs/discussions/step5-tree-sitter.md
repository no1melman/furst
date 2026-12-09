# Step 5: tree-sitter grammar for `.fu`

Neovim + Nix flakes. Topic 1 was discussed; the user then asked for the rest to be done without
stopping ("just get it all done", 2026-12-09), so topics 2–7 record what was built.

## Decided
- [x] 1. Grammar in `tree-sitter-furst/` in this repo. Flake outputs: `furstc` (backend + `libfurst_rt.a`;
      CMake `FURST_RT_INSTALL_PATH` bakes the runtime's store path in), `furst` (`buildDotnetModule`, wrapped so
      `furstc`, `ar`, `cc` are on `PATH`; NuGet lockfile `nix/deps.json`), `tree-sitter-furst` (`buildGrammar`,
      `generate = true`, so the generated parser is not committed), `furst-nvim` (parser + queries + `nvim/`
      runtime files), `templates.default` (project flake whose devshell provides `furst`)
- [x] 2. `nix develop .#treesitter` (tree-sitter, node, clang); `dev.sh ts-generate | ts-test | ts-parse`.
      `TREE_SITTER_LIBDIR` points at `tree-sitter-furst/build/`
- [x] 3. External scanner after tree-sitter-python: `_newline`, `_indent`, `_dedent` (zero-width, one dedent per
      call). A row starting with a lone `|` emits nothing, so it continues the `then` above it
- [x] 4. Node names: `let_definition` (name, type_parameters, parameters, return_type, value | body),
      `struct_declaration`, `module_declaration`, `open_declaration`, `library_declaration`, `then_expression`
      (condition, consequence, alternative), `binary_expression`, `unary_expression`, `application`,
      `qualified_name`, `field_access`, `struct_expression`, `generic_type`, `type_hole`, literals. Precedence
      follows ADR-0012 §3; user operators sit just above `then`
- [x] 5. Highlights: general captures first (Neovim lets later patterns win). Builtin types and conversion
      functions by name, type parameters by the ADR-0010.1p name shape
- [x] 6. Indentation: Neovim's built-in tree-sitter has no indent engine, so `nvim/lua/furst/indent.lua` indents
      after a line ending in `=` or `{` and outdents `}`. `indents.scm` is shipped for nvim-treesitter users
- [x] 7. 31 corpus tests in `test/corpus/`; `ts-test` also parses `examples/*.fu`. The F# tests' inline sources
      are not parsed: many are deliberately invalid

## Found along the way
- The lexer has no comment syntax and no string literals (tasks.md "Known Issues")
