# CLAUDE.md

This project is creating a new programming language heavily based on F#. The frontend is currently implemented in F#, and the backend uses LLVM LIR (LLVM Intermediate Representation) for code generation.

in all interactions be extremely concise and sacrifice grammer for the sake of concision

## Versioning

the minor version in `VERSION` tracks checked-off epic tasks in `EPICS.md`. after each task is marked `[x]`, increment the minor version in `VERSION` to match the total count of checked tasks. e.g. 35 checked tasks = `0.35.0`

a fix that ticks no task bumps the patch (`0.100.0` → `0.100.1`); the next ticked task resets it to 0

## Build & Test

all commands run via `dev.sh` inside nix devshells: `nix develop .#<shell> -c ./dev.sh <command>`.

- **backend**: `nix develop .#backend -c ./dev.sh <cmd>` — `configure [mode]`, `build`, `test`, `fmt`, `fmt-check`, `lint`, `clean`, `rebuild`, `cycle`, `gen-fixtures`, `preflight`
- **frontend**: `nix develop .#frontend -c ./dev.sh <cmd>` — `fe-test`, `fe-build`
- **full**: `nix develop .#default -c ./dev.sh publish [mode]` (builds both frontend + backend; halves: `publish-be [mode]`, `publish-fe`)
- **integration**: `nix develop .#default -c ./dev.sh int-test` (needs `publish` first)
- **CI**: `.github/workflows/ci.yml`, one composite action per build step in `.github/actions/`. Releases: `.github/workflows/release.yml`, see `docs/discussions/release-process.md`

## Plan

at the end of each plan, give a list of unresolved questions to answer, if any. make the questions extremely concise. sacrifice grammer for the sake of concision

## ADRs are immutable

never edit an existing ADR in `docs/adr/`. accepted ADRs: amendment file `ADR-000N.V-<slug>.md` (V = amendment count) or a superseding ADR with the next number. proposed ADRs: amendment file `ADR-000N.Vp-<slug>.md`; on acceptance collapse ADR-000N + all its `.Vp` files into one ADR-000N (Accepted). see `docs/adr/README.md`. before recording any decision, check existing ADRs + `docs/discussions/` for conflicts and raise them first.
