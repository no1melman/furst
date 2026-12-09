# Session Handoff

## What was worked on
Milestone 1 step 3 is done (cb69bc7): top-level constant values. A top-level `let` stays a zero-param function and a reference calls it (backend `emit_constant_ref`, used when a name isn't a local). Externals from other files/libraries with no params are typed as their value (`Pipeline.signatureType`). `StructResolver` splits a dotted name at the longest prefix naming a visible top-level value, so `origin.x`, `Mod.origin.x`, `seg.start.x` are field access. `private let` is honoured (`LetBinding.Visibility`).

## Current state
- Only worktree: `main` on `feat/mvp-roadmap` @ the sign-off commit after cb69bc7, not pushed. Green: backend 92, frontend 695 (0 skipped), integration 81.

## Next step
Milestone 1 step 4: EPICS 8.1 + 8.5, generic types in annotations only (type application representation, `<…>` in type position).

## Key decisions / constraints
- Top-level values: option A (zero-param function) chosen over LLVM globals. The constant-only rule is **deferred to step 5** (FFI), when re-evaluation becomes observable; ~30 test harnesses use `let run = f x` and would need rewriting if calls are banned. Parked under step 5 in tasks.md.
- Parked in "Assess later": constants as literals at use sites (`[<Literal>]`-style, value in `.fsi`), and aggregate constants as `unnamed_addr` rodata globals (with step 6).
- Library struct constants don't work yet: `.fsi` writes struct types as `i32` (existing Known issue).
- `.claude/tasks.md` is a stale legacy list; the live list is root `tasks.md`.
- **Show every change as a diff and wait for a yes**, one per message, every layer during a feature step.
- Integration tests must run inside the devshell: `nix develop .#default -c ./dev.sh publish`, then `nix develop .#default -c dotnet test tests/Furst.Integration.Tests` (outside it, `cc` is missing and everything exits 1).
- Unchanged: rebase, don't merge. ADRs are immutable. Don't tick EPICS boxes or bump VERSION (0.66.0) without confirmation: Epics 6 and 7 still await their ticks.
