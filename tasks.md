# Furst Tasks

## Done — Frontend (prior sessions)
- [x] Basic token types and parser (BasicTypes, CommonParsers)
- [x] Two-phase row parser with indentation nesting (TestTwoPhase)
- [x] Position tracking on all tokens (Line, Column, TokenLength)
- [x] AST expression types (LanguageExpressions)
- [x] Row → ExpressionNode builders (rowToExpression, buildFunctionDefinition, etc.)
- [x] Result-based error handling with source positions
- [x] AstBuilderTests: variable bindings, functions, binary ops, function calls, errors
- [x] CLI (`Cli.fs`) with `help`, `lex`, `ast`, `check`, `build`, `run`, `new` commands
- [x] Pretty-printed AST tree output (indented, human-readable)
- [x] Lowering pass with lambda lifting and name mangling
- [x] .fso protobuf serialization (FsoWriter)
- [x] Frontend call-name rewriting for lambda-lifted functions

## Done — Backend (this session)
- [x] Epic 1: Build infrastructure (CMake, flake.nix, clang-format, clang-tidy, skeleton)
- [x] Epic 2: .fso reader (error types, internal C++ types, protobuf deserialization, fixtures)
- [x] Epic 3: LLVM IR emitter (literals, arithmetic, let bindings, functions, calls, lambda lifting)
- [x] Epic 4: Compilation pipeline (.ll/.o/exe output, optimization O0-O3, debug info, linker, furstc-backend CLI)
- [x] Epic 5: Project system (furst new, furst.yaml, furst build/run, library .a + .fsi manifest, export keyword, dependencies, multi-file, workspaces)

## Done — Type System (started this session)
- [x] TypeInference.fs — Algorithm W implementation (type vars, unification, occurs check, inference)
- [x] Wired into lowering pipeline — inferred types flow through to .fso

## Done — Epic 6 (this session)
- [x] Epic 6: Type System & Operators
  - [x] 6.1 Hindley-Milner type inference — Algorithm W implemented, wired into lowering
  - [x] 6.2 Type unification — unify, occurs check, substitution composition
  - [x] 6.3 Typed AST — inferTypes builds type map, applyInferredTypes rewrites lowered defs
  - [x] 6.4 Operator definition — operators stay as AST nodes, not desugared to function calls
  - [x] 6.5 Precedence and associativity
  - [x] 6.6 Backend type-aware codegen — fadd/fsub/fmul for floats, typed manifests, typed debug info
  - [x] 6.7 Backend type ICEs with source locations — binary op, call arity, call arg type, return type
  - [x] 6.8 End-to-end type system tests — typed/inferred/mixed params, let bindings, double arithmetic, entry point i32 constraint

## In progress — branch `feat/frontend-foundations` (worktree `../foundations`, unmerged)

Agent stopped at sign-off after items 1–3. Committed, not yet tested as a whole.
- [x] 1. Per-expression source locations (e6419a6)
- [x] 2. Let types per binding, not per function+name (928539b)
- [x] 3. Nested functions capture enclosing `let` values (9fd641c)
- [ ] 4. Cross-file inference: structs + function signatures from other files visible; fix executables calling library dependencies (`MyLib.Utils.f 21` → `ret 0`)
- [ ] 5. Parser gaps: underscores in identifiers, `_` param, `(f x).field`, field access on top-level constant values
- [ ] 6. Unskip the 3 frontend + 1 integration skipped tests if they now pass

## Queued
- [ ] Replace `if`/`elif`/`else` with `then` (ADR-0012 §6): `cond then a | b`, chains, unit-only no-false-branch form; keep backend if-codegen; drop `if`/`elif`/`else` keywords; `match` stays reserved for Epic 9; convert ~25 tests
- [ ] Epic 8: generics — after ADR-0010 review

## Next — road to BCL MVP

Full breakdown in `EPICS.md` (Epics 7–16), dependency graph in `docs/roadmap-mvp.md`.

- [x] Epic 6 rest: structs (awaiting EPICS tick) — 6.8 type registration, 6.9 construction, 6.10 field access, 6.11 backend codegen, 6.12 tests
- [x] Epic 7: Core expressions & control flow (ADR-0012, awaiting EPICS tick) — bool, comparisons, if/elif/else (to be replaced by `then`), division, u8…u64, bitwise, conversions, `let rec`, guaranteed self tail calls
- [ ] Epic 8: Generics (ADR-0010 §1–4) — curried types, let-polymorphism, generic structs, monomorphisation, cross-library generics
- [ ] Epic 9: Sum types & pattern matching (ADR-0002) — Option/Result, match, exhaustiveness
- [ ] Epic 10: Traits (ADR-0010 §5–7) — trait/impl, constraints, operator traits, derive
- [ ] Epic 11: Heap & refcounting (ADR-0004/0006 MVP cut) — Ptr<T>, recursive types, retain/release
- [ ] Epic 12: FFI & runtime (ADR-0011) — extern, RawPtr, furst_rt (panic, startup, alloc)
- [ ] Epic 13: First-class functions & closures (ADR-0013)
- [ ] Epic 14: Drop + use (ADR-0005)
- [ ] Epic 15: Strings & collections (ADR-0007 MVP cut)
- [ ] Epic 16: BCL MVP — Utf8, Console, File, Tcp, Json, Http
- Post-MVP: Epic 17 HKT, Epic 18 memory optimisations, Epic 19 green threads
- [ ] Scoped partial record construction (design idea logged in memory)

## Known Issues
- [ ] Parser doesn't accept underscores in identifiers
- [x] Non-exported functions use ExternalLinkage (should use InternalLinkage)
- [ ] Workspace builds dependencies redundantly (needs build caching)
- [ ] Parser doesn't accept `_` as parameter name (wildcard pattern)
- [ ] Forward-ref checker doesn't check let binding values (visibility test skipped)
- [x] Newer backend `.fso` fixtures are gitignored (`*.fso`) — fresh checkout fails 11 backend tests until `./dev.sh gen-fixtures`; `cycle` doesn't regenerate (`test`/`cycle` now run `ensure-fixtures`)
- [ ] EPICS.md 6.7 (backend type ICEs) done per last handoff but unchecked — awaiting confirmation
- [x] Lexer: keyword prefixes lex as keywords — identifiers like `left`, `model`, `letter`, `typeName` break (fix before BCL)
- [ ] Structs from another source file not visible (needs two-phase parse-then-lower; same root cause as cross-file function types)
- [ ] Field access on top-level values (`let origin = ...` then `origin.x`) unsupported; top-level value refs unsupported in backend generally
- [ ] Field access on call results `(make 1 2).x` doesn't lex
- [x] Library function named `main` also emitted as `furst_main` — only executables should rename (`furstc --library`)
- [x] Missing-runtime link error reuses `UnsupportedExpression{linker}` — needs own error variant (`LinkError`)
- [x] Linker command doesn't quote paths (spaces break linking) — `cc`, `ar` and `furstc` now get argv, no shell
- [x] `furst_main` called as `i32(i32 argc)` — switch to fixed `i32()` when `args : unit` lands (7.11)
- [x] (on feat/frontend-foundations, unmerged) Expressions carry no source positions — type errors and panics point at the enclosing top-level function, not the expression
- [x] (on feat/frontend-foundations, unmerged) Let types are kept per function by name (`BodyTypes`) — the same name bound with different types (shadowing, or in two `if` branches) gets one type
- [x] (on feat/frontend-foundations, unmerged) Nested functions capture only enclosing parameters, not enclosing `let` values
- [ ] Executables can't call into a library dependency: qualified `MyLib.Utils.f 21` lowers to `ret 0`, `open`ed call fails entry-point type check ("must return i32"); root cause not investigated
- [ ] Library function named `main` with an empty module path would still emit symbol `main` (clashes with the runtime's C `main`); libraries always have a module path today
