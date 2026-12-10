# Roadmap: Language MVP

**Goal:** give Furst the language and runtime primitives needed to write its core libraries **in Furst**, starting with Console and File. The compiler plan stops at primitives. The libraries themselves are written by hand on top of them, and what they need feeds back into the language.

## Principles

- **The compiler provides primitives, not library types.** `String`, `List`, `Map`, `HashSet`, JSON, HTTP and so on are library types. Each gets its own ADR when it is designed (representation, algorithms, trade-offs), not before.
- **ADRs are immutable.** Changes go through `ADR-000N.Vp` amendments (see `docs/adr/README.md`).
- **Libraries pull language features.** After the first milestone, the next feature is whichever one the library being written needs.

## Where the language is today

`i32`/`i64`/`float`/`double`, `u8`…`u64`, `bool`, `char`, `unit`, arithmetic, comparisons, bitwise operators, division with a zero check, conversions, `let`, `let rec`/`and` with guaranteed self tail calls, named and nested functions, modules, libraries, structs, HM inference without polymorphism, a small C runtime (`runtime/`). Branching is still `if`/`elif`/`else` in the parser (ADR-0012 replaces it with `then`).

Not yet: generics, sum types, traits, function values, C interop, arrays, slices, heap, threads.

## Milestone 1: first libraries (Console, File)

The smallest set of features that lets Console and File be written in Furst.

| Step | Work | Where |
|---|---|---|
| 1 | Finish `feat/frontend-foundations`, including **executables calling library functions** (today `MyLib.Utils.f 21` compiles to `ret 0`) and cross-file types | `tasks.md` "In progress" |
| 2 | `then` replaces `if`/`elif`/`else`: `cond then a \| b`, chains, unit-only form; the `if`/`elif`/`else` keywords are removed from the parser | ADR-0012 §6; EPICS 7.12 |
| 3 | Top-level constant values (`let oRdOnly = 0`) in the backend | `tasks.md` "Known issues" |
| 4 | Generic types in annotations only: type application representation, `<…>` in type position | EPICS 8.1, 8.5 |
| 5 | Tree-sitter grammar for `.fu` (highlighting, indentation) for the syntax of steps 1–4, installed into Neovim via the flake; steps 6–7 extend it. Moved up from last (2026-12-09) so the language is readable sooner | `tasks.md` |
| 6 | FFI core: `extern`, `RawPtr<T>`, the `unsafe: true` gate, `furst_rt_open/read/write/close` wrappers (plain libc calls for now) | EPICS 12.1–12.6, 12.8; ADR-0011, ADR-0011.1p, ADR-0011.4p, ADR-0003.1p §3 |
| 7 | `b"..."` byte strings, `T[N]` arrays with `[a; b; c]`, bounds-checked indexing, `Slice<T>` | EPICS 12.10, 15.1–15.3; ADR-0007.1p, ADR-0007.2p |
| 8 | LSP, diagnostics only: new `frontend/src/lsp` project on `Furst.Compiler` and `Ionide.LanguageServerProtocol`, stdio, wired into Neovim via `furst-nvim`. Needs `furst check` to run inference and the caret fix first. Hover and go-to-definition later (position-indexed symbol table, ADR-0001). Added 2026-12-09 so the libraries are written with editor feedback | `tasks.md` |
| 9 | Plain sum types (no type parameters) and `match`, so File reports why something failed as a type. `Result<E, T>` follows with generics. Added 2026-12-10 | EPICS 9.1–9.3, 9.5–9.8 without type parameters; ADR-0002 |

```
foundations ─► `then` ─► top-level constants ─┐
8.1 + 8.5 ──────────────────────────┴─► tree-sitter ─► FFI core ─► byte strings, arrays, slices ─► LSP ─► sum types, `match` ─► Console, File (hand-written)
```

**Done when:** a library project under `bcl/` provides `Console.print` and `File.open/read/write/close` over `i32` file descriptors, written in Furst, and an executable uses it to copy a file to stdout. Errors are sum types; the raw codes stay inside the library.

## Milestone 2 onward: features pulled by the libraries

No fixed order. Each is taken on when a library needs it.

| Feature | ADRs | EPICS |
|---|---|---|
| `f -1` error, literal inference | ADR-0012.1p | 7.16, 7.18 |
| Full generics (let-polymorphism, monomorphisation) | ADR-0010, ADR-0010.1p | 8 |
| Sum types, `match`, `Option`, `Result<E, T>`, distinct types, `let` destructuring | ADR-0002, ADR-0002.1p, ADR-0002.2p | 9 |
| Traits, operator traits, `Drop` | ADR-0010 | 10 |
| Scope-owned resources, `use` as a pin | ADR-0005, ADR-0005.2p | 14 |
| Arenas, `Ptr<T>`, recursive types | ADR-0006.1p, ADR-0006.2p, ADR-0004.1p, ADR-0004.2p | 11 |
| Function values, closures, frontend simplifier, `[<Inline>]`, pipe | ADR-0013, ADR-0013.1p | 13, 7.17 |
| Cooperative M:1 green threads, `epoll` | ADR-0003.1p | (to plan) |
| Enforced style: naming, formatter | ADR-0014 | (to plan) |

## Library types that will need their own ADRs

Designed when written, each with its own decision record: `String` (encoding, SSO, interpolation), `List`, dictionaries/`Map`, `HashSet`, JSON, TCP, HTTP.

## Post-MVP

M:N scheduling, preemption and growable stacks (ADR-0003); the refcounted default allocator, reuse analysis and stack-to-heap promotion (ADR-0004, ADR-0006); higher-kinded types (ADR-0010 §8); Windows.
