# Session Handoff

## What was worked on
Design session, no compiler code. Audited the 2026-11-27 re-plan against ADRs 0001–0009 and `docs/discussions/memory.md`, and recorded every decision as a proposed amendment (`ADR-000N.Vp`) instead of editing ADRs. Rewrote `docs/roadmap-mvp.md` as a language-only MVP: primitives only, Console/File hand-written in Furst. Commits on `feat/mvp-roadmap`: c6ebd38, a1e71af, 86cf8d2 — not pushed, not merged.

## Current state
- `feat/mvp-roadmap` (worktree `main`): docs only this session; last known green (backend 91, frontend 652/3 skip, integration 61/1 skip).
- `feat/frontend-foundations` (worktree `../foundations`): items 1–3 committed but never tested together; items 4–6 open.
- Audit checklist `docs/discussions/adr-audit-2026-11-28.md`: chunks 1–9, 10a–c done; 10 rest, 11, 12, 13 parked (see `tasks.md` "Parked design questions").

## Next step
Milestone 1 step 1 (of 7; step 7 = tree-sitter grammar before writing Console/File): on `../foundations`, run all three suites, then items 4–6 (cross-file inference + executables calling libraries first, `MyLib.Utils.f 21` → `ret 0`), merge into `feat/mvp-roadmap`. Then step 2: `then` replaces `if`/`elif`/`else` (parser keywords at `Parsers.fs:118-121`).

## Key decisions / constraints
- **ADRs are immutable.** Accepted → `ADR-000N.V-slug.md` or supersede. Proposed → `ADR-000N.Vp-slug.md`, collapsed into one ADR on acceptance. See `docs/adr/README.md`.
- **MVP = language + runtime primitives only.** No heap list; `String`/`List`/`Map`/JSON/HTTP are user-written libraries, each with its own ADR later. Never change language semantics to suit a library.
- Small chunks: one design topic per message, rest parked.
- Decided (all `.Vp`): arena-first memory, arenas a lifetime tree not nested memory (0006.1p/.2p); scope-owned resources, `use` is a pin (0005.2p); M:1 cooperative green threads, no sync (0003.1p); explicit `Ptr<T>` recursion (0004.1p); distinct types, unwrap by destructuring `let (Email e) = v` (0002.2p); `Result<E, T>` (0002.1p); type params `A`/`T`+capital (0010.1p); literal inference, `u8 300` truncates, `f -1` error (0012.1p); simplifier + `[<Inline>]`, pipe in stdlib (0013.1p); `b"..."` = `Slice<u8>` (0007.1p); arrays `[a; b; c]`, primitives only (0007.2p); `unsafe:` gates extern (0011.1p); style enforced by compiler (0014), no `_` in identifiers, `_` wildcard (0014.1p).
- `if`/`elif`/`else` is gone: `then` is base language (Milestone 1 step 2).
- Assess later (in `tasks.md`): `indirect` keyword, dot-methods, `bitwise T { }` scope, list destructuring.
- Don't tick EPICS boxes or bump VERSION (0.66.0) without user confirmation.
