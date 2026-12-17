# Epics

> **Rule:** Mark a feature `[x]` only after the user confirms they're happy with it. Never auto-check.
> **Rule:** Ensure after a task is checked off the relevant ADR coverage table is updated as well.

## ADR Coverage

| ADR | Title | Status | Covered by | % Done |
|-----|-------|--------|-----------|--------|
| 0001 | Symbol tracking | Proposed | 5b.7, 5b.8, 5b.10 | 100% |
| 0002 | Type system & inference | Proposed | 6.1–6.3, 6.8–6.12, 9.1–9.10 | 30% |
| 0003 | Async/green threads | Proposed | 19.1 | 0% |
| 0004 | Memory ownership | Proposed | 11.1–11.8, 18.1 | 0% |
| 0005 | Resource management | Proposed | 14.1–14.4 | 0% |
| 0006 | Allocation strategy | Proposed | 11.1, 18.1 | 0% |
| 0007 | String/collection types | Proposed | 15.1–15.5 | 20% |
| 0008 | Module system | Accepted | 5b.1–5b.16 | 94% |
| 0009 | Monadic AST parsing | Accepted | 5c.1–5c.10 | 100% |
| 0010 | Generics & traits | Proposed | 8.1–8.11, 10.1–10.10, 17.1–17.4 | 0% |
| 0011 | FFI & runtime | Proposed | 12.1–12.9 | 78% |
| 0012 | Core expressions & control flow | Proposed | 7.1–7.18 | 0% |
| 0013 | First-class functions & closures | Proposed | 13.1–13.7 | 0% |

## Epic 1: Build Infrastructure

- [x] 1.1 CMakeLists.txt — C++23, find_package, format/lint targets, GTest discovery
- [x] 1.2 flake.nix — multi-shell (frontend, backend, default)
- [x] 1.3 .clang-format config
- [x] 1.4 .clang-tidy config
- [x] 1.5 Skeleton src/ and tests/ — backend.h/.cpp stub, smoke GTest, prove full build works

## Epic 2: .fso Reader

- [x] 2.1 Error types — structured error enum used across reader and emitter
- [x] 2.2 Internal C++ types — structs mirroring proto (FunctionDef, Expression, etc.)
- [x] 2.3 FsoReader — read .fso, validate 8-byte header, deserialize, map to internal types
- [x] 2.4 Fixture .fso files — generated from real Furst source via frontend tests
- [x] 2.5 Tests — roundtrip .fso → internal types, invalid file/header/proto errors

## Epic 3: LLVM IR Emitter

- [x] 3.1 Module + function scaffolding — emit empty `main` returning 0, verify valid IR
- [x] 3.2 Integer literals + arithmetic — i32 constants, add/subtract/multiply, identifier lookup
- [x] 3.3 Variable bindings — `let x = expr` as alloca/store/load
- [x] 3.4 Function definitions — typed params, return type, body
- [x] 3.5 Function calls — direct calls with args
- [x] 3.6 Lambda-lifted functions — `outer$inner` naming, captured params as extra args (frontend call rewrite fixed)
- [x] 3.7 Tests — 28 tests, fixture .fso → emitted IR, tested as each feature landed

## Epic 4: Compilation Pipeline

- [x] 4.1 Wire `compile()` entrypoint — .fso → LLVM module → output .ll
- [x] 4.2 Object code emission — TargetMachine::emit, in-process, configurable target triple
- [x] 4.3 Linking — .o → executable via system linker (cc)
- [x] 4.4 CompileOptions — output format (.ll/.o/exe), optimization level (O0-O3)
- [x] 4.5 Integration test — .fso → executable → run → check exit code (42!)
- [x] 4.6 Debug info — DICompileUnit, DISubprogram, DILocation on instructions for gdb/lldb source mapping
- [x] 4.7 Hook into frontend `build` command — `furstc` CLI + `furstc-backend` in build/

## Epic 5: Project System

- [x] 5.1 `furst new -n MyApi -o ./myapi` — scaffold project dir with `furst.yaml`, `src/main.fu`, `.gitignore`
- [x] 5.2 `furst.yaml` schema — name, version, type (executable/library), entry, targets
- [x] 5.3 YAML parser in frontend — add YamlDotNet, parse `furst.yaml` into project config
- [x] 5.4 `furst build` without args — find nearest `furst.yaml`, build the project
- [x] 5.5 Target triple construction — yaml `arch`+`os` → triple string, pass to backend
- [x] 5.6 Output conventions — `bin/` for final output, `build/` for intermediates (.fso, .o, .ll)
- [x] 5.7 `furst run` — build + execute, pass through command-line args
- [x] 5.8 Library projects — `type: library` produces `.a` via `ar`, `.fsi` manifest, `export` keyword
- [x] 5.9 Project references — `dependencies:` in yaml, manifest-based `declare`, linked against `.a`
- [x] 5.10 Multi-file compilation — `sources:` list in yaml, merged in order, single compilation unit
- [x] 5.11 Workspace support — `furst-workspace.yaml` listing projects, builds all in order

## Epic 5b: Module System

> ADR: [ADR-0008](docs/adr/ADR-0008-module-system.md), [ADR-0001](docs/adr/ADR-0001-symbol-tracking.md) | Discussion: [modules-namespaces-bcl](docs/discussions/modules-namespaces-bcl.md)
>
> ADR-0001 (symbol tracking) is implemented by the scoped symbol table (5b.7–5b.10) — two-pass collection + validation approach.
> ADR-0008 (module system) is the primary driver for all tasks in this epic.

- [x] 5b.1 `mod` keyword parsing — parse `mod Name` blocks with indentation-scoped body, dotted names (e.g. `mod Api.Types`) build hierarchy structurally
- [x] 5b.2 Implicit mod from filesystem — filename becomes mod name, directories extend lib path (e.g. `src/collections/list.fu` with yaml root `Furst` → lib `Furst.Collections`, mod `List`)
- [x] 5b.3 `lib` keyword parsing — parse `lib Path` in library projects only (compile error in executables), relative to yaml root name, overrides filesystem-derived lib path
- [x] 5b.4 Yaml schema update — add `library: name:` field for root lib name (library projects only). Top-level `name:` remains as project name for all project types
- [x] 5b.5 Visibility flip — remove `export` keyword, switch to public-by-default. Remove `ExportedFuncDef`/`TopExportedFunction` from AST and lowering, update parser and all tests
- [x] 5b.6 `private` keyword — private-to-mod scoping for functions and types, replaces `export` as the visibility modifier
- [x] 5b.7 Scoped symbol table — symbols keyed by fully qualified path (`lib.mod.name` for libraries, `mod.name` for executables), enforced declaration order (F#-style)
- [x] 5b.8 No-shadowing enforcement — compile error on duplicate symbol at same fully qualified path, language-wide
- [x] 5b.9 `open` keyword — brings direct mods under specified lib path into scope, shallow only (not sub-paths)
- [x] 5b.10 Qualified access — resolve `List.map`, `Furst.Collections.List.map` etc. through scoped symbol table
- [x] 5b.11 Additive mod merging — multiple files contribute to same mod; second file must use explicit `mod` (filesystem convention would give wrong name)
- [x] 5b.12 Proto/fso update — add module path and `is_private` visibility flag to .fso format (replaces lost export status)
- [x] 5b.13 Manifest update — `.fsi` carries fully qualified `lib.mod.function` paths, not just flat function names
- [x] 5b.14 Backend module-aware codegen — namespaced symbol names in LLVM IR
- [x] 5b.15 Entry point convention — compiler finds function named `main` in last source file's implicit mod, executable projects only
- [ ] 5b.16 Tests — mod scoping, lib paths, open resolution, qualified access, shadowing errors, implicit mods, private visibility, additive merging, entry point

Deferred:
- `extend mod` for cross-package module augmentation
- Nested mods via `=` syntax
- `internal` visibility (package-private)

## Epic 5c: Monadic AST Parser

> ADR: [ADR-0009](docs/adr/ADR-0009-monadic-ast-parsing.md) | Discussion: [monadic-ast-parsing](docs/discussions/monadic-ast-parsing.md)
>
> Replaces `AstBuilder.fs` with composable FParsec-style combinators over token streams. Preserves two-phase architecture (lex → Row trees → AST), adds operator precedence, threads symbol table through parse state.

- [x] 5c.1 `TokenCombinators.fs` — core combinator library: `ParseState`, `TParser<'a>`, operators (`>>=`, `|>>`, `>>.`, `.>>`, `.>>.`, `<|>`), helpers (`preturn`, `pfail`, `optional`, `many`, `many1`, `choice`, `chainl1`), primitives (`expect`, `expectName`, `expectNumber`, `expectType`, `peek`), state combinators (`registerSymbol`, `registerType`)
- [x] 5c.2 `ExpressionParser.fs` — precedence-based expression parsing: atom → application → unary → multiply → add, with `NegateExpression` support
- [x] 5c.3 `StatementParser.fs` — typed/untyped params, let bindings, lib/open declarations, struct field/body parsers
- [x] 5c.4 `RowParser.fs` — row-level dispatch, let/func detection, function definition, mod/mod-body, struct chains, body recursion, file entry point
- [x] 5c.5 `NegateExpression` AST variant — added to Expression union, handled in TypeInference, LambdaLifting, FsoWriter
- [x] 5c.6 Wire `Compiler.fs` — replace `AstBuilder.rowToExpression` with `RowParser.parseFile`, update CLI commands
- [x] 5c.7 Update all tests — switched from `AstBuilder` to `RowParser`/`TokenCombinators` entry points
- [x] 5c.8 Delete `AstBuilder.fs` — removed from fsproj, file deleted, dead code cleaned from `Ast.fs`
- [x] 5c.9 Folder restructure — `Tokenise/` (Parsers, StructParser, Lexer) and `Parse/` (combinators, parsers) as sibling dirs
- [x] 5c.10 Naming cleanup — `createAST` → `tokenise`, `rowReader` → `printRow`, `fakeTokenListOption` → `alwaysSome`, `isIndentifierChar` → `isIdentifierChar`

## Epic 6: Type System & Operators

> ADR: [ADR-0002](docs/adr/ADR-0002-type-system.md) (phases 1–4: primitives, inference, unification, typed AST)
>
> ADR-0002 phases 5–7 (sum types, pattern matching, generics) deferred to Epic 11.

- [x] 6.1 Hindley-Milner type inference — Algorithm W in the frontend, infer types for all expressions
- [x] 6.2 Type unification — unify type variables, detect mismatches, produce clear errors with source locations
- [x] 6.3 Typed AST — replace `Inferred` with concrete types after inference, flow through to .fso
- [x] 6.4 Operator definition — `let (+) a b = ...` syntax for user-defined operators, infix usage desugars to function call
- [x] 6.5 Precedence and associativity — builtin precedence table, user operators default to lowest precedence
- [x] 6.6 Backend type-aware codegen — emit `fadd`/`fsub` for floats, `add`/`sub` for ints based on inferred types
- [x] 6.7 Type errors in backend — reject type mismatches with source locations from .fso
- [x] 6.8 Struct type registration — register struct types in type environment, fields as typed records
- [x] 6.9 Struct construction expression — `Point { x = 1, y = 2 }` syntax, type-checked against definition
- [x] 6.10 Field access expression — `p.x` syntax, resolves to field index + type
- [x] 6.11 Backend struct codegen — bare minimum: LLVM named struct types, stack alloca, GEP for construction and field access. No heap/arena — just enough to prove structs work before memory model ADR
- [x] 6.12 Tests — type inference roundtrips, mixed-type errors, struct construction and field access

Unresolved questions:
- user-declarable precedence (`infixl 6 +`) or fixed table?
- what operator symbols allowed? just math, or custom like `<|>`, `>>=`?

> **Roadmap:** see [docs/roadmap-mvp.md](docs/roadmap-mvp.md). Milestone 1 (Console and File written in Furst) needs only: foundations, 8.1 + 8.5, 12.1–12.6 + 12.8 + 12.10, 15.1–15.3. Everything else is pulled in by library needs.
> Each feature task is a vertical slice: proto change (if any) → frontend → backend → tests at every layer it touches.

## Epic 7: Core Expressions & Control Flow

> ADR: [ADR-0012](docs/adr/ADR-0012-core-expressions.md)
>
> No dependencies. Unblocks byte-level code, branching and loops-by-recursion.

- [x] 7.1 `bool` type — `true`/`false` literals, `TBool` in inference, proto `BOOL`, LLVM `i1`
- [x] 7.2 Comparison operators — `= <> < > <= >=`, same-type operands, `bool` result, signed/unsigned/float `icmp`/`fcmp`
- [x] 7.3 Logical operators — `&&`, `||` (short-circuit via basic blocks), `not`
- [x] 7.4 Division & remainder — `/`, `%`, zero check before `sdiv`/`udiv`/`srem`/`urem` → `furst_panic`; float division follows IEEE (inf/NaN)
- [x] 7.5 Integer widths — `i8 i16 u8 u16 u32 u64` through lexer, inference, proto, emitter; unsigned picks `udiv`/`lshr`/`icmp u*`
- [x] 7.6 Literal suffixes, hex & binary — `42uy 42L 42UL 3.14f 0xFF 0b1010 1_000`, range-checked at compile time
- [x] 7.7 Bitwise operators — `&&& ||| ^^^ ~~~ <<< >>>`, shift amount masked to width
- [x] 7.8 Precedence table — full ADR-0012 §3 table in `ExpressionParser`, tests for every level pair
- [x] 7.9 Conversions — `i8 … u64 float double char` as conversion functions, trunc/ext/`fptosi.sat`
- [x] 7.10 `char` type — `'a'`, escapes, `'\u{…}'`, LLVM `i32`
- [x] 7.11 `unit` type — `()` literal, `ignore`, non-final body expressions must be `unit`
- [x] 7.12 `then` branching (bool shorthand) — `cond then a | b`, chains `a then x | b then y | z`, unit-only form without false branch, lowest precedence, emitted as blocks + `phi`; `if`/`elif`/`else` removed (ADR-0012 §6)
- [x] 7.13 `let rec` & `and` — self-reference only with `rec`, mutual recursion groups, symbol table + inference support
- [x] 7.14 Guaranteed self tail calls — tail-position detection, self tail call → jump to entry block (holds at `-O0`); other tail calls marked `tail`
- [ ] 7.15 Tests — inference, emitted IR, integration programs (fib, gcd, UTF-8 byte-mask examples, deep recursion that would overflow without 7.14)
- [ ] 7.16 Minus spacing — `f -1` is a compile error with fix-it (`f (-1)` / `f - 1`); fix misnamed `LetBindingTests` "f -1 parses as subtraction" test (it tests `f - 1`)
- [ ] 7.17 Pipe operators — `[<Inline>] let (|>) x f = f x` and `<|` in the standard library (ADR-0013.1p); needs function-typed parameters (Epic 13) and the frontend simplifier
- [ ] 7.18 Integer literal inference — an unsuffixed integer literal gets a type variable constrained to integer types, defaulting to `i32` when nothing fixes it (`x &&& 0x3F`, `x <<< 3` on `u8`); range check after resolution; float literals likewise default to `double` (ADR-0012 §2)

## Epic 8: Generics

> ADR: [ADR-0010](docs/adr/ADR-0010-generics-and-traits.md) §1–4, §8
>
> Depends on Epic 7 (needs `bool` and `then` for meaningful generic tests). Structs (6.8–6.11) should land first so generic structs can be built.

- [x] 8.1 Curried type representation — replace `InferType` cases with `TCon`/`TApp`/`TFun`/`TVar`, primitives as `TCon`, all existing tests pass unchanged
- [ ] 8.2 Constructor arity table — type environment records arity per constructor, "`List` expects 1 type argument" errors
- [ ] 8.3 Type schemes — environment maps names to `∀vars. type`, `generalize`, `instantiate`
- [ ] 8.4 Let-polymorphism — generalise top-level and local function lets, value restriction for non-functions, `let rec` monomorphic in own body
- [x] 8.5 Generic syntax in type position — `<A, B>` in annotations, struct declarations and after function names; implicit params from uppercase unknown names
- [ ] 8.6 HKT guard — parser accepts `f<a>` on type variables and bare constructors in `impl`; checker rejects with "higher-kinded types are not supported yet"
- [ ] 8.7 Generic structs — `struct Pair<A, B>`, construction and field access instantiate type args
- [ ] 8.8 Monomorphisation pass — reachability walk from entry/public roots, specialise each generic function per concrete type args, mangle `name$T1$T2`, `.fso` contains only concrete defs
- [ ] 8.9 Polymorphic recursion check — detect unbounded instantiation, compile error
- [ ] 8.10 Generics across libraries — `.fsi` `GenericDefs` section (typed AST), consumer instantiates, `linkonce_odr` linkage in backend
- [ ] 8.11 Tests — identity/compose at several types, generic structs, mangling, cross-library instantiation, error messages

## Epic 9: Sum Types & Pattern Matching

> ADR: [ADR-0002](docs/adr/ADR-0002-type-system.md) §5–7 (replaces old Epic 11)
>
> Depends on Epic 8. Non-recursive sum types live on the stack; recursive ones need Epic 11.

- [ ] 9.1 Sum type declarations — `type Option<T> = | Some of T | None`, multi-field cases `| Pair of i32 * i32`, registered as constructors with arity
- [ ] 9.2 Case constructors as expressions — `Some 5`, `None`, typed through inference
- [ ] 9.3 Layout — tag (smallest int that fits) + payload sized to the largest case, aligned; proto `SumDef` + backend named types
- [ ] 9.4 Tuples — `(a, b)` expressions and `A * B` types, as anonymous structs
- [ ] 9.5 `match` expression — `match x with | Some v -> v | None -> 0`, literal, wildcard `_`, variable, case and tuple patterns, nested patterns, `when` guards
- [ ] 9.6 Match compilation — decision tree → LLVM `switch` on tag + field loads
- [ ] 9.7 Exhaustiveness & redundancy checking — missing-case errors list the uncovered patterns, unreachable arms are errors
- [ ] 9.8 `match` in tail position keeps the 7.14 tail-call guarantee
- [ ] 9.9 Standard `Option<T>`, `Result<E, T>`, `Ordering` in a prelude available to every file
- [ ] 9.11 Distinct types — `type X = Y` (never interchangeable), wrap with `X v`, unwrap by destructuring `let (X raw) = v`, `private` opaque types, operators carry over between the same type, erased before `.fso` (ADR-0002.2p)
- [ ] 9.12 Irrefutable patterns in `let` — tuples, structs, distinct types; refutable patterns only in `match`
- [ ] 9.10 Tests — construction, matching, nested patterns, exhaustiveness errors, layout sizes

## Epic 10: Traits

> ADR: [ADR-0010](docs/adr/ADR-0010-generics-and-traits.md) §5–7 (replaces old Epic 7)
>
> Depends on Epic 8. HKT (Functor/Applicative/Monad) deferred to post-MVP Epic 17.

- [ ] 10.1 `trait` declarations — methods with `(self)`, `own self`, `Self`, default method bodies, `requires` superclasses
- [ ] 10.2 `impl Trait for Type` — method set checked against trait, default methods filled in, generic impls with `where`
- [ ] 10.3 Coherence — orphan rule, one impl per (trait, type), overlapping generic impls rejected
- [ ] 10.4 Constraints in schemes — `where T : Trait` syntax, inferred constraints when no signature, superclass entailment
- [ ] 10.5 Resolution — after monomorphisation each trait call resolves to one impl, direct call; missing impl error at the instantiating call site
- [ ] 10.6 Operator traits — `Add Sub Mul Div Rem Neg Eq Ord Bits`, built-in impls for primitives (still emitted as raw instructions), user impls dispatch as calls
- [ ] 10.7 Method naming — trait methods callable unqualified or `Trait.method`, ambiguity error when two traits clash
- [ ] 10.8 `[<Derive(Eq, Ord, Hash, Show)>]` for structs and sum types
- [ ] 10.9 Reserve `>>=` `<$>` `<*>` for standard library use (ADR-0010 §8.6)
- [ ] 10.10 Tests — resolution, defaults, superclasses, coherence errors, operators on user types, derive

## Epic 11: Heap & Refcounting

> ADR: [ADR-0004](docs/adr/ADR-0004-memory-ownership.md), [ADR-0006](docs/adr/ADR-0006-allocation-strategy.md) — MVP cut (replaces old Epic 8)
>
> Depends on Epic 9 (recursive sum types) and Epic 12.4 (`furst_rt` alloc). MVP: plain refcounting over `malloc`. Reuse analysis, arenas, stack promotion are post-MVP (Epic 18).

- [ ] 11.1 Heap block layout — `[refcount | alloc_id | data]` header, `furst_alloc`/`furst_retain`/`furst_release` in runtime
- [ ] 11.2 `Ptr<T>` type — heap allocation of any value, auto-deref at use sites
- [ ] 11.3 Recursive sum types — explicit `Ptr<T>` on recursive fields in the declaration, auto-wrap at construction, auto-deref in `match`; unboxed recursion → error with `Ptr` fix-it (ADR-0004)
- [ ] 11.4 Retain/release insertion — retain on share, release at last use / scope exit, release on all exit paths of `then` and `match` branches
- [ ] 11.5 Generated drop glue — per heap type, release each heap field then free; called at refcount zero
- [ ] 11.6 Ownership of function arguments — borrow by default (no refcount traffic), move when stored/returned; inferred from body per ADR-0004
- [ ] 11.7 `copy` keyword — deep copy for types whose fields are all copyable
- [ ] 11.8 Leak & double-free tests — integration tests under ASan/LSan via backend `asan` configure mode

## Epic 12: FFI & Runtime

> ADR: [ADR-0011](docs/adr/ADR-0011-ffi-and-runtime.md)
>
> Depends on Epic 7 (integer types) and EPICS 8.1 + 8.5 (generic types in annotations, for `RawPtr<T>` and `Slice<T>`; ADR-0007.1p). The C runtime (12.4–12.6) is separate code and can be built alongside Epics 8–10.

- [x] 12.1 `extern` declarations — syntax, optional C symbol name, required annotations, boundary type check
- [x] 12.2 Backend extern emission — LLVM `declare` + direct `call`, C calling convention
- [x] 12.3 `RawPtr<T>` and `Furst.Unsafe.RawPtr` intrinsics — `null isNull offset read write cast sizeOf`
- [x] 12.4 `runtime/` C library — `furst_rt.h`, `libfurst_rt.a` built by CMake, installed to `build/`
- [x] 12.5 `furst_panic` — runtime-internal: message + source location to stderr, exit 101; the division-by-zero check calls it. No `panic` builtin (ADR-0011.5p); bounds checks don't panic (ADR-0007.3p)
- [x] 12.6 Startup — C `main` captures argc/argv, calls Furst entry point; backend links `libfurst_rt.a` into executables
- [ ] 12.7 `[<Align(Preserve)>]` required on any struct crossing the C boundary: `extern` params/returns and `RawPtr<S>` targets (compile error otherwise)
- [x] 12.8 `unsafe: true` yaml flag gating `open Furst.Unsafe` and `extern` declarations (built now, not deferred)
- [x] 12.9 Tests — call `write` to stdout, `getpid`, `malloc`/`free` round trip, panic exit code and message
- [x] 12.10 Byte string literals — `b"..."` (ASCII + `\n \r \t \\ \" \0 \xHH`), `Slice<u8>` over static data with hidden trailing NUL, `Unsafe.ptr`, `Slice.length`/bounds-checked access as intrinsics (ADR-0007.1p)

## Epic 13: First-Class Functions & Closures

> ADR: [ADR-0013](docs/adr/ADR-0013-closures.md)
>
> Depends on Epic 8 (generic higher-order functions) and Epic 11 (heap envs).

- [ ] 13.1 Function types in annotations — `i32 -> i32`, curried, right-associative
- [ ] 13.2 Named functions as values — null-env adapters, two-word function value layout
- [ ] 13.3 Lambdas — `fun x -> body`, single and multi-line
- [ ] 13.4 Closure conversion — escaping lambdas capture into refcounted env; non-escaping keep lambda lifting
- [ ] 13.5 Partial application — fewer args than arity → closure; over-application split into call + call
- [ ] 13.6 Indirect calls in backend — call through code pointer with env as hidden first arg
- [ ] 13.7 Tests — higher-order generics (`map`, `fold`), returned closures, captured heap values freed correctly

## Epic 14: Resource Management

> ADR: [ADR-0005](docs/adr/ADR-0005-resource-management.md) (replaces old Epic 9)
>
> Depends on Epic 10 (Drop is a trait) and Epic 11 (drop on refcount zero).

- [ ] 14.1 `Drop` trait — user impl runs before generated field drop glue
- [ ] 14.2 `use` binding — drop at scope exit on every path, value can't escape the scope
- [ ] 14.3 Standalone `use x` — attach scope-exit drop to an existing binding
- [ ] 14.4 Tests — files closed on early return paths, nested `use`, drop order (reverse declaration)

## Epic 15: Collection Primitives

> ADR: [ADR-0007](docs/adr/ADR-0007-string-collection-types.md), [ADR-0007.1p](docs/adr/ADR-0007.1p-byte-string-literals.md), [ADR-0007.2p](docs/adr/ADR-0007.2p-collection-primitives-only.md) — primitives only; `String`, `List`, `Map` are not language types in the MVP
>
> Depends on EPICS 8.1 + 8.5 (generic types in annotations).

- [x] 15.1 `T[N]` fixed-size arrays — stack, value semantics, `[a; b; c]` literal (`;` separator), LLVM array type
- [ ] 15.2 Indexing and length — element access with a fallback, never a panic (ADR-0007.3p), length as intrinsics
- [ ] 15.3 `Slice<T>` — view over an array or static data, slice-of-slice; rule that slices of stack arrays can't outlive the array (ADR-0007.2p open)
- [ ] 15.4 Range syntax for slicing and array initialisation for large buffers (ADR-0007.2p open)
- [ ] 15.5 Tests — literals, out-of-range element access, slices over arrays and `b"..."`

## Epic 16: Core Libraries (user-written, not compiler work)

> Written in Furst by the user as library projects under `bcl/`, on top of the primitives above. Not compiler work: the compiler plan is done when these can be written. Listed so their needs feed back into the language.

- [ ] 16.1 `bcl/` workspace scaffold
- [ ] 16.2 Console and File over `furst_rt_*` I/O wrappers (ADR-0003.1p)
- [ ] 16.3 Later: text, collections, TCP, JSON, HTTP — designed when written

## Epic 17: Higher-Kinded Types (post-MVP)

> ADR: [ADR-0010](docs/adr/ADR-0010-generics-and-traits.md) §8 — behind `experimental: [hkt]`

- [ ] 17.1 Kind inference — `Star | KArrow | KVar`, unify, default to `*`
- [ ] 17.2 Remove the 8.6 guard behind the flag
- [ ] 17.3 `Functor`, `Applicative`, `Monad` traits with `<$>` `<*>` `>>=`, forwarding to existing concrete functions
- [ ] 17.4 Tests — generic code over `Option`, `Result<E>`, `List`

## Epic 18: Memory Optimisations (post-MVP)

> ADR: [ADR-0004](docs/adr/ADR-0004-memory-ownership.md), [ADR-0006](docs/adr/ADR-0006-allocation-strategy.md), [ADR-0007](docs/adr/ADR-0007-string-collection-types.md)

- [ ] 18.1 Refine tasks — reuse analysis, stack-to-heap promotion, arena allocator + `[<Allocator(Arena)>]`, mimalloc, SSO, string interpolation, `Align(Packed)`

## Epic 19: Async Runtime & Green Threads (post-MVP)

> ADR: [ADR-0003](docs/adr/ADR-0003-async-task-scheduler.md) (old Epic 12)

- [ ] 19.1 Refine tasks from ADR-0003 — runtime library, scheduler, `green fn arg`, yield insertion, context switching, I/O integration, channels, non-atomic refcount boundary

## Future Features (to discuss)

- **User-defined infix operators** — `let (|>) = pipeForward` pattern, pipe-forward as stdlib not syntax

## Project Structure Convention

```
myproject/
├── furst.yaml
├── src/
│   └── main.fu          # entry point (executables)
├── bin/                  # final output (executable or .a)
└── build/                # intermediates (.fso, .o, .ll)
```

## Workspace Structure

```
mycompany/
├── furst-workspace.yaml
├── services/
│   ├── api/
│   │   ├── furst.yaml   # type: executable
│   │   └── src/main.fu
│   └── worker/
│       ├── furst.yaml   # type: executable
│       └── src/main.fu
└── libs/
    └── shared/
        ├── furst.yaml   # type: library
        └── src/lib.fu
```

## furst.yaml Schema

```yaml
# Executable project
name: myapi              # project name (all project types)
version: 0.1.0
type: executable
entry: src/main.fu

targets:
  - arch: x86_64
    os: linux

dependencies:
  - path: ../libs/shared  # project reference
```

```yaml
# Library project
name: furst-collections  # project name (used locally, e.g. output filenames)
version: 0.1.0
type: library

library:
  name: Furst.Collections  # fully qualified lib root (what consumers see/open)

sources:
  - src/list.fu           # → Furst.Collections.List (implicit)
  - src/map.fu            # → Furst.Collections.Map (implicit)

targets:
  - arch: x86_64
    os: linux
```
