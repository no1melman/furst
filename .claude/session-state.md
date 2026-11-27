# Session Handoff

## What was worked on
Re-planned the road to a BCL MVP (web server, JSON, file, network, UTF-8): `docs/roadmap-mvp.md`, ADRs 0010 (generics + traits, HKT deferred but kept possible), 0011 (FFI + C runtime), 0012 (core expressions), 0013 (closures), and EPICS 7–19 broken into ~110 tasks. Then ran agents in worktrees and merged into `feat/mvp-roadmap`: structs (6.8–6.12), Epic 7 complete (bool, comparisons, division with panic, u8…u64, literals, bitwise, conversions, char, unit, if/elif/else, `let rec`/`and`, guaranteed self tail calls), C runtime `runtime/` (panic, startup → `furst_main`, refcount alloc), backend fixes (internal linkage, link errors, argv-based linking, auto fixture regen).

## Current state
- `feat/mvp-roadmap` (worktree `main`): all green — backend 91, frontend 652/3 skip, integration 61/1 skip. Not merged to `main`, not pushed. VERSION still 0.66.0, no EPICS boxes ticked (user confirms).
- `feat/frontend-foundations` (worktree `../foundations`): agent stopped at sign-off after items 1–3 (per-expression locations, let scoping, closures capture lets), committed but not tested as a whole. Items 4–6 remain — see `tasks.md` "In progress".
- **Blocker for BCL:** executables can't call library dependencies (`MyLib.Utils.f 21` → `ret 0`). Item 4 covers it.

## Next step
Finish `feat/frontend-foundations`: run all three suites on it, then do items 4–6 (cross-file inference + the library-call bug first), merge into `feat/mvp-roadmap`. Then switch `if` to `then`.

## Key decisions
- Branching: `then` replaces `if`/`elif`/`else` — `cond then a | b`, chains `a then x | b then y | z`, unit-only form without false branch, lowest precedence. `match x with` stays as the full pattern construct (Epic 9). `with` kept free for record update. Docs updated (ADR-0012 §6), parser not yet changed.
- Generics: `<T>` in type position only, curried `TCon`/`TApp` representation, monomorphisation in the frontend (backend stays concrete), libraries ship typed AST of generics in `.fsi`.
- Traits: `trait`/`impl … for`, `where T : Trait`, orphan rule, operators are traits, called as free functions. HKT deferred behind `experimental: [hkt]`; mappable type param goes last (`Result<E, T>`).
- MVP cuts: blocking single-thread HTTP server, plain refcount over malloc, no SSO/interpolation/arenas/green threads, Linux only.
- Workflow: bare repo at `../`; worktrees live next to `main` (agent `isolation: worktree` fails — no `origin/main` ref). Integration tests need `./dev.sh publish` first.

## Open questions for the user
Review ADRs 0010–0013 (still Proposed). Recursive sum types: auto-box vs `Ptr<T>`? Dot-method syntax? `unsafe: true` gate now? Single-thread HTTP for MVP OK? `&&&` vs `&`? Shift amount same type vs i32? `f -1` as application?
