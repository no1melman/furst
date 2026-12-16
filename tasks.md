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

## Done — branch `feat/frontend-foundations` (rebased onto feat/mvp-roadmap, branch + worktree deleted)

Items 1–6 done 2026-11-29.
- [x] 1. Per-expression source locations (37716e9)
- [x] 2. Let types per binding, not per function+name (6b42fc0)
- [x] 3. Nested functions capture enclosing `let` values (f362497)
- [x] 4. (edf9d6c, bf44386) Cross-file inference: structs + function signatures from other files visible; fix executables calling library dependencies (`MyLib.Utils.f 21` → `ret 0`)
- [x] 5. (7d16f7d, c3c7e06, ea046ee, f3c0a2f, de6f15e; top-level field access moved to step 3) Parser gaps: `_` wildcard (params, patterns) and a compile error with camelCase fix for `_` in identifiers (ADR-0014.1p; today both silently misparse), `(f x).field`, field access on top-level constant values
- [x] 6. (f737e82) Unskipped 3; the private top-level value test waits for step 3

## Assess later
- [ ] `s[i]` and `s[a..b]` returning a `Result` (parked, user 2026-12-16; ADR-0007.5p "Open"). Until then, named functions: `somethingOr` with a fallback, or ones that cannot fail like `Slice.clamp`
- [ ] Division by zero and out of memory under errors-first (ADR-0011.5p "Open", user 2026-12-11): an error value or a fault, as today (ADR-0012 §4). Ideas for division: a fallback form like `Slice.itemOr`, a non-zero divisor type, or `Result` once Epic 9 exists
- [ ] Triple-quoted literals `"""..."""` for text over several lines (user, 2026-12-11; `docs/discussions/step7-byte-strings.md` item 1). The lexer works a row at a time and `stripComments` blanks every line starting with `//` before lexing, so both must learn to skip the inside of such a literal
- [ ] Null from C (user, 2026-12-10): Furst has no nulls, but an `extern` can return a null `RawPtr`, and today only convention (the wrapper calls `RawPtr.isNull`) stops it reaching ordinary code. Idea: an annotation on the wrapper function that makes the compiler analyse its whole body and prove no unchecked pointer gets out. Alternative: a nullable pointer type for `extern` returns that must be checked before use (needs `Option`/`match`, Epic 9). Needs its own ADR
- [ ] `RawPtr.read`/`write` at an unaligned address are undefined behaviour, as in C: leave it, or add unaligned versions (`docs/discussions/step6-rawptr.md`, item 5). Matters for parsing binary data
- [ ] Recursive types alternatives to explicit `Ptr<T>` (ADR-0004.1p): `indirect` keyword (Swift-style, marked in the declaration, no `Ptr` in the type); stack-placed `Ptr` targets for trees that never escape (memory.md "Recursive data types")
- [ ] Dot-method syntax (`p.eq q`): revisit once the BCL shows whether pipes plus free functions read badly
- [ ] List destructuring (user design): `[ ;; b ]` tail-end elements, `[ a; _ ]` head-end, `[ a;; b ]` both ends, `[ a :: b ]` head + rest. Idea: in `let`, element bindings come out as `Option<T>` (rest as `List<T>`) so the pattern can't fail; alternative: one `Option` for the whole pattern. Decide with Epic 9
- [ ] `bitwise T { }` scope: single-char `& | ^ << >> ~` inside the block; no bare `then`/`match` inside (clash on `|`). Decide after writing `Furst.Text.Utf8` with literal inference (7.18)
- [ ] Parallel lowering: since bf44386 files infer+lower serially in file order, each seeing earlier files' signatures. Options: (1) dependency-level scheduling (independent files in parallel, forward-ref rule guarantees a DAG); (2) top-level signatures on exports (Chunk 10, ADR-0002) make it fully parallel for free. Revisit if build times show it, or when Chunk 10 is decided
- [ ] `then` block branches (`let` or several expressions inside a branch): left out in step 2 (continuation rows only). Revisit if the libraries need them; ADR-0012 §6 mentions "its own indented block"
- [ ] Blocks as `let` values (`let r =` followed by several rows, F#-style): an error for now, needs an AST change. Decide with `then` block branches
- [ ] `|` row indented deeper than the row above (aligned style) becomes its body and errors; only same-indent `|` rows work
- [ ] Top-level constants as literals at use sites (F# `[<Literal>]`-style): fold the value into each reference, library constants carry their value in the `.fsi` manifest; removes the O0 call and the cross-library call. With the simplifier (ADR-0013.1p §1.4)
- [ ] Aggregate constants (structs, later arrays/`b"..."`) as one `unnamed_addr` read-only global each, referenced by address so identical copies merge; with step 6 (byte strings need rodata globals anyway)
- [ ] Performance: large arrays by value. Arrays are whole LLVM values, so each copy, call and return is expanded per element (4096 × `i32` passed and returned: 3.3s of codegen, 385 KB of code). Keep them in memory instead: `memcpy` for copies, pass and return by pointer. No language change. Revisit when `Array.fill` makes big arrays common
- [ ] Documentation: something new rather than doc comments; prefer self-documenting code. `///` reserved meanwhile (ADR-0015)
- [ ] Rename AST `IfExpression` (and `.fso` proto, backend `if.then`/`if.else` blocks) to `then` wording: internal only, optional

## Parked design questions — `docs/discussions/adr-audit-2026-11-28.md`
Not blocking Milestone 1; take up when the relevant epic starts. One topic per message.
- [ ] Chunk 10 rest: top-level signatures (ADR-0002), incl. type holes (`List<_>`) in exported signatures (ADR-0010.3p §4); any-operator-symbol (old 7.6)
- [ ] Chunk 11: prelude contents; no-shadowing vs `match`/lambda variables; orphan-rule unit; `then … |` inside a `match` arm
- [ ] Chunk 12: stale docs/statuses, incl. an ADR-0008.1 amendment for its `'a`, `Node`, `let main = 0` examples
- [ ] Chunk 13: naming for functions/values/modules/constants; formatter on build (rewrite vs fail); state that built-in primitives are lowercase (ADR-0014)
- [ ] Before Epic 13: ADR-0012.2p bans calls in top-level values, so ADR-0013 §1's `let add5 = add 5` is an error at top level; neither ADR says so
- [ ] Proposed ADRs (0010–0015 and all `.Np` amendments) await review and collapse on acceptance

## Queued
- [ ] Core module and SDK (ADR-0016, user 2026-12-11): built-ins declared in `lib Furst` in this repo, shipped with every compiler; the framework beside it in the SDK. Until then the compiler supplies built-ins under their final full names. Open: intrinsic declaration syntax, `[<Cleanup(Reason = "...")>]` behaviour, linking, one framework library or several
- [ ] Epic 8 (rest): generics — after ADR-0010 review
- [ ] Docs site on GitHub Pages (user, 2026-12-10), after the wrappers. First page: low-level I/O, i.e. the rules from `docs/discussions/step6-io-wrappers.md`, incl. why `open` takes pointer + length. Framework undecided, compare first: mdBook, Hugo, Eleventy, Astro, React-based ones (Docusaurus, Next.js). Repo is public, Pages is off, no CI yet

## Next — Milestone 1: first libraries (Console, File)

See `docs/roadmap-mvp.md`. Compiler work stops at primitives; Console/File are hand-written in Furst.

- [x] Epic 6 rest: structs — 6.8 type registration, 6.9 construction, 6.10 field access, 6.11 backend codegen, 6.12 tests
- [x] Epic 7: Core expressions & control flow (ADR-0012; 7.1–7.14 ticked, 7.15 lacks the UTF-8 byte-mask example) — bool, comparisons, if/elif/else (to be replaced by `then`), division, u8…u64, bitwise, conversions, `let rec`, guaranteed self tail calls
- [x] 1. Finish `feat/frontend-foundations` (incl. executables calling libraries)
- [x] 2. (3fc48bf) `then` replaces `if`/`elif`/`else` (ADR-0012 §6): `cond then a | b`, `|` continuation rows, no block branches; `if`/`elif`/`else` reserved with hint errors
- [x] 3. Top-level constant values in the backend, incl. field access on them (`origin.x`); `private let` honoured. Constant-only rule deferred to step 6 (FFI)
- [x] 4. EPICS 8.1 + 8.5 — generic types in annotations only: `TCon`/`TApp` (ADR-0010.2p), `List<i32>`/`T`/`List<_>` (ADR-0010.3p) and `<T>` lists parse; checker rejects type params, generic structs and every application until 8.3–8.7. Design log: `docs/discussions/step4-generic-annotations.md`
- [x] 5. Tree-sitter grammar for `.fu` (`tree-sitter-furst/`, external indent scanner, highlights/indents/folds, 31 corpus tests) and flake outputs `furst`, `furstc`, `tree-sitter-furst`, `furst-nvim`, `templates.default`; see README "Writing Furst". Pulled forward from step 7 (2026-12-09) to make the language readable sooner; steps 6–7 extend it. Design log: `docs/discussions/step5-tree-sitter.md`
- [x] Before 6: comments per ADR-0015 + ADR-0015.1p (`//` own line only, one line, code above and below, `///` an error; `//` after code is a definable operator): lexer, tree-sitter, nvim
- [x] 6. FFI core — EPICS 12.1–12.6, 12.8; `furst_rt_open/read/write/close`; extend the grammar (`extern`)
  - [x] Top-level values are constants (ADR-0012.2p): calls are a compile error, so nothing runs before `main`
  - [x] An `extern` can't be named outside its project (ADR-0011.2p)
  - [x] `extern` syntax: lexer, parser, AST, tree-sitter; the checker still rejects it
  - [x] `extern` through checker, `.fso`, backend (12.1, 12.2), gated by `unsafe: true` in `furst.yaml` (12.8 stays open until the gate covers `open Furst.Unsafe`)
  - [x] (076bab5) `RawPtr<T>` + intrinsics (12.3), `RawPtr<T>` in `extern` types, the `unsafe` gate on `Furst.Unsafe` with or without an `open` (12.8), pointer types in the `.fsi` manifest (ADR-0011.3p)
  - [x] (1110475) Dependency calls were typed `i32` in the `.fso`: wrong answers with no error
  - [x] (f9f9305) `furst_rt_open/read/write/close` wrappers, ADR-0011.4p
  - [x] EPICS 12.4, 12.6, 12.9 ticked, VERSION 0.95.0. 12.5 stays open: the `panic` builtin (needs `b"..."`) and bounds checks come with step 7
- [x] Roadmap part 2 squash-merged as PR #6 (`ffff302`, 2026-12-11): comments through step 6 plus byte strings
- [ ] 7. **Next:** `b"..."`, `T[N]` arrays, indexing, `Slice<T>` — EPICS 12.10, 15.1–15.3; extend the grammar. Design log: `docs/discussions/step7-byte-strings.md`
  - [x] (3478144) `b"..."` lexes: one line, ASCII or `\n \r \t \\ \" \0 \xHH`; non-ASCII is an error that spells out its UTF-8 bytes
  - [x] (fb888b7) `Slice<T>` built-in type like `RawPtr<T>`, no `unsafe` needed; a byte string is `Slice<u8>`
  - [x] (4a52268) `.fso` + backend: read-only `unnamed_addr` global with hidden NUL, slice is `{ ptr, i64 }`; `Slice<T>` in `.fsi` manifests; tree-sitter `byte_string`
  - [x] (718b518) `Slice.length : Slice<T> -> i64`; `Furst` opened in every file (ADR-0016)
  - [x] (b8ee7a2) `Unsafe.ptr : Slice<T> -> RawPtr<T>` behind `unsafe: true`; `tests/programs/run/hello-bytes` prints through `furst_rt_write`
  - [x] (5f16699) `Slice.itemOr fallback i s`: element `i`, or `fallback` when out of range; never panics (ADR-0007.3p). `Slice.item i s : Option<T>` can follow with Epic 9; `s[i]` decided with array literals (15.1)
  - [x] (351fdec) No `panic` builtin: Furst code can't raise panics; the runtime catches at the boundary and returns errors (ADR-0011.5p). EPICS 12.5 ticked, VERSION 0.97.0
  - [ ] Arrays `T[N]`, `[a; b; c]` (15.1, 15.2), slices of arrays (15.3); ADR-0007.2p "Open", one at a time:
    - [x] 1. Slice outliving its stack array: inferred locality, no annotations; a local slice can't be returned or passed to a self tail call; `copy s` gives a heap copy, with Epic 11 (ADR-0007.4p, user 2026-12-16)
    - [x] 2. Filling large buffers: `let buf : u8[4096] = Array.fill 0uy`, size from the annotation; elements separated by `;` or a newline (ADR-0007.5p, user 2026-12-16)
    - [x] 2b. Comprehensions `[for i in 0..9 -> i * i]` over constant ranges and arrays, built after `Array.fill` (ADR-0007.5p, user 2026-12-16)
    - [x] 3. `a..b` includes both ends; `Slice.clamp first last s` for sub-slices, `Slice.ofArray` for array to slice; no `s[i]` or `s[a..b]` for now (ADR-0007.5p, user 2026-12-16)
    - [ ] 4. Build 15.1–15.3 per ADR-0007.4p and ADR-0007.5p
      - [x] `T[N]` types and `[a; b; c]` literals, lexer to backend, tree-sitter
      - [ ] **Next:** `Array.fill x`, size from the annotation
      - [ ] `Slice.ofArray` with the locality check, `Slice.clamp`
      - [ ] Comprehensions `[for i in 0..9 -> i * i]`
  - [x] (46511bf) EPICS 12.10 ticked, VERSION 0.96.0
- [ ] 8. LSP, diagnostics only (roadmap step 8): `frontend/src/lsp` on `Furst.Compiler` + `Ionide.LanguageServerProtocol` (regen `nix/deps.json`), stdio, `vim.lsp.start` in `furst-nvim`. First fix Known Issues: `furst check` without inference, caret off by one, `furst build q.fu` crash. Hover/go-to-definition later (position-indexed symbol table, ADR-0001)
- [ ] 9. Plain sum types (no type parameters) + `match`: EPICS 9.1–9.3, 9.5–9.8, before the File library, which reports errors as sum types (user, 2026-12-10). Named case fields (`WriteBlocked of Remaining: i64`) are wanted but in no ADR: design first
- Then: features pulled by the libraries (roadmap "Milestone 2 onward"); library types (`String`, `List`, `Map`, `HashSet`, JSON, HTTP) each get their own ADR when designed

## Known Issues
- [ ] EPICS 7.15 left unticked: no UTF-8 byte-mask example program in the tests
- [ ] `LICENSE-MIT` copyright line is "2023 Callum Linington" (from git history); user to confirm the holder
- [x] (c438c3d) Same-named functions in two modules shared one, opened names beat locals, and an `open` leaked into other files; all gave wrong results with no error
- [x] (4c9477d) A nested function couldn't call an earlier function of its own file ("forward reference")
- [x] (6e4fbdb) Backend accepted short, unknown and duplicate function names
- [x] (7432438) A nested `()` function also ran where it was defined
- [x] (5a20342) No comment syntax (ADR-0015)
- [ ] No `"..."` string literals (`StringLiteral` exists in the AST, unused; `"..."` will be the UTF-8 `String`). `b"..."` done in 3478144
- [ ] `furst build ./bs.fu` names the module `.` : functions come out as `@.__Bs__greeting`. Found 2026-12-11
- [ ] Grammar and compiler can drift: `tree-sitter-furst/grammar.js` mirrors the lexer by hand. Every syntax change must update it (`./dev.sh ts-test`)
- [ ] `nix/deps.json` (NuGet lockfile for `packages.furst`) must be regenerated when a `PackageReference` changes: `nix build .#furst.fetch-deps && ./result nix/deps.json`
- [x] (ea046ee) `let my_value = 1` silently parses as function `my` with an empty body; should be a compile error (ADR-0014.1p)
- [x] Non-exported functions use ExternalLinkage (should use InternalLinkage)
- [x] (4935a57) A multi-row `let` value silently kept only its last row, dropping calls in the earlier rows; now an error
- [x] (331e338) Rows indented under an expression, `open`, `lib` or `struct` row were silently dropped (`x` then `    + 41` returned `x`); now an error
- [ ] `struct Point { x: i32; y: i32 }`: the compiler rejects `;` between fields of a struct declaration, tree-sitter accepts it (construction takes `;` in both). Decide which is right
- [ ] Lex errors inside struct bodies (e.g. `x: i32 // note`, a stray `$`) report FParsec's generic error at the `struct` line, not the real position or hint
- [ ] `frontend/src/proto/FurstAst.cs` is generated by hand after a `.proto` change: `protoc -I proto --csharp_out=frontend/src/proto proto/furst_ast.proto`; no `dev.sh` command, nothing checks it is current
- [ ] Parse errors print twice (stderr with the caret, then stdout), and the CLI wraps messages at 80 columns when its output is redirected
- [ ] Workspace builds dependencies redundantly (needs build caching)
- [x] (c3c7e06) `let f _ = 1` silently parses as `f` with no params; `_` wildcard unsupported (ADR-0014.1p)
- [ ] Forward-ref checker doesn't check let binding values (visibility test skipped)
- [x] Newer backend `.fso` fixtures are gitignored (`*.fso`) — fresh checkout fails 11 backend tests until `./dev.sh gen-fixtures`; `cycle` doesn't regenerate (`test`/`cycle` now run `ensure-fixtures`)
- [x] EPICS.md 6.7 (backend type ICEs) ticked
- [x] Lexer: keyword prefixes lex as keywords — identifiers like `left`, `model`, `letter`, `typeName` break (fix before BCL)
- [x] (bf44386) Structs from another source file not visible (needs two-phase parse-then-lower; same root cause as cross-file function types)
- [x] Field access on top-level values (`let origin = ...` then `origin.x`) unsupported; top-level value refs unsupported in backend generally
- [x] Field access on call results `(make 1 2).x` doesn't lex (f3c0a2f)
- [x] Library function named `main` also emitted as `furst_main` — only executables should rename (`furstc --library`)
- [x] Missing-runtime link error reuses `UnsupportedExpression{linker}` — needs own error variant (`LinkError`)
- [x] Linker command doesn't quote paths (spaces break linking) — `cc`, `ar` and `furstc` now get argv, no shell
- [x] `furst_main` called as `i32(i32 argc)` — switch to fixed `i32()` when `args : unit` lands (7.11)
- [x] Expressions carry no source positions — type errors and panics point at the enclosing top-level function, not the expression
- [x] Let types are kept per function by name (`BodyTypes`) — the same name bound with different types (shadowing, or in two `if` branches) gets one type
- [x] Nested functions capture only enclosing parameters, not enclosing `let` values
- [x] (edf9d6c: backend looked up dotted name, declared mangled) Executables can't call into a library dependency: qualified `MyLib.Utils.f 21` lowers to `ret 0`, `open`ed call fails entry-point type check ("must return i32"); root cause not investigated
- [ ] Library function named `main` with an empty module path would still emit symbol `main` (clashes with the runtime's C `main`); libraries always have a module path today
- [ ] `furst build q.fu` (bare filename, no directory) crashes: `Directory.CreateDirectory("")` in `Commands.Build.run`
- [ ] `let private f (x: i32) = x` (F# order; Furst wants `private let`) silently defines a function called `private` with parameters `f` and `x`. Should be an error with the fix. Found 2026-12-10
- [x] (168f413) Using a `unit` name (`let y = ()` then `f y`) crashed the backend: regression from 6e4fbdb
- [x] (1110475) Calls into a dependency were typed `i32` in the `.fso`, whatever they return (`FsoWriter.resolveExprType`): `Dep.A.big () > 5uy` compares as signed and gives the wrong answer with no error, and passing a `unit` result on crashes the backend. Found 2026-12-10
- [ ] `furst check` doesn't run type inference — `let f = true + 1` reports OK; only `build` catches type errors
- [ ] Error caret is one column right of the reported column (`Compiler.formatError`: pads `col` spaces, but `col` is 1-based)
- [ ] Library manifest (`.fsi`) writes struct-typed params/returns as `i32` (`BuildCommand.fs` `typeToString`); a library function taking a struct gets the wrong type in callers. Needs struct defs in the manifest
- [x] (de6f15e) `let f () =` silently drops the `()` parameter: defines `f` with no params, so `f ()` fails "arity mismatch: expected 0 params, got 1". The `()` matches neither param parser, `letBlockParser` backtracks and the row falls to plain tokens
