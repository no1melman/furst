# Roadmap: BCL MVP

**Goal:** get Furst to the point where its base class library can be written in Furst. The first BCL modules are:

| Module | Needs from the language |
|---|---|
| `Furst.Text.Utf8` | bytes (`u8`), bitwise ops, comparisons, branching, slices |
| `Furst.IO.File` | calling C (`open`/`read`/`write`/`close`), `Result`, `Drop`/`use`, byte buffers |
| `Furst.Net` (TCP) | calling C (`socket`/`bind`/`listen`/`accept`), structs with C layout, `Drop`/`use` |
| `Furst.Json` | recursive sum types (heap), pattern matching, `String`, `List`, `Map` |
| `Furst.Http` (server) | all of the above, plus first-class functions (handlers) and a loop that never ends (tail calls) |

**Where the language is today (0.66.0):** `i32`/`i64`/`float`/`double`, `+ - *`, `let`, named functions, nested functions (lambda-lifted), direct calls, modules, libraries, HM inference without polymorphism. Structs parse but can't be built or read. There is no bool, comparison, branching, division, bitwise op, unsigned type, string value, heap, sum type, generic type, function value or C interop.

## MVP cuts

To reach the BCL quickly, these are deliberately **out of the MVP** and come after it:

- Green threads and async (ADR-0003). The MVP HTTP server is **blocking and single-threaded**: accept, handle, respond, loop.
- Arena allocators, reuse analysis, stack-to-heap promotion (ADR-0004/0006). The MVP heap is plain refcounting over `malloc`.
- Small-string optimisation and string interpolation (ADR-0007).
- Higher-kinded types and Functor/Applicative/Monad traits (ADR-0010 §8, kept possible but not built).
- Associated types, `Align(SIMD)`, `Slice` of fixed arrays.
- Windows. MVP targets Linux (x86_64, aarch64) over libc.

## Milestones

Each milestone is an epic in `EPICS.md`. Arrows show hard dependencies.

```
E6  structs (finish) ─┐
E7  core expressions ─┼─► E8 generics ─┬─► E9  sum types + match ─┐
                      │                └─► E10 traits ─────────────┤
                      └─► E12 FFI + runtime ─────────────┐         │
                                                         ▼         ▼
                                     E11 heap + refcount (needs E9, E12)
                                                         │
                                     ┌───────────────────┼──────────────────┐
                                     ▼                   ▼                  ▼
                              E13 closures        E14 Drop + use     E15 strings + collections
                                     └───────────────────┴──────────────────┘
                                                         ▼
                                                  E16 BCL MVP
```

| Epic | Title | ADR | Unlocks |
|---|---|---|---|
| E6 (rest) | Structs: construction, field access, codegen | 0002 | records, C structs |
| E7 | Core expressions & control flow | 0012 | branching, bytes, bitwise, loops-by-recursion |
| E8 | Generics | 0010 §1–4 | `Option<T>`, `List<T>`, generic functions |
| E9 | Sum types & pattern matching | 0002 §5–7 | `Option`, `Result`, JSON values |
| E10 | Traits | 0010 §5–7 | operators over any type, `Drop`, `Copyable`, `Eq`, `Ord`, `Hash` |
| E11 | Heap & refcounting | 0004, 0006 (MVP cut) | recursive types, sharing, `Ptr<T>` |
| E12 | FFI & runtime | 0011 | files, sockets, `malloc`, panics, process args |
| E13 | First-class functions & closures | 0013 | `List.map f`, request handlers, partial application |
| E14 | Resource management | 0005 | `use file = ...`, automatic close |
| E15 | Strings & collections | 0007 (MVP cut) | `String`, `List<T>`, `Slice<T>`, `Bytes`, `Map<K,V>` |
| E16 | BCL MVP | — | Utf8, File, Net, Json, Http |

## Parallel tracks

The frontend is one pipeline (lex → parse → infer → lower → `.fso`) and the backend is another (`.fso` → LLVM). Work that adds a language feature touches both, so features land as vertical slices:

1. Agree the `.fso` proto change first (the contract).
2. Frontend and backend sides can then be built at the same time.
3. Integration tests close the slice.

Epics that can run alongside each other without fighting over the same code:

- E6 (rest) alongside E7: both touch the parser and emitter, so do them one after the other on the same branch, but they don't depend on each other.
- E12's C runtime library (`runtime/`) is separate code and can start as soon as E7 lands.
- E9 and E10 both rework type inference heavily, so run them one after the other.

## Definition of MVP done

A Furst program, using only the Furst BCL, that:

1. listens on a TCP port,
2. parses an HTTP/1.1 request,
3. reads a JSON file from disk,
4. decodes it, changes a field, encodes it,
5. responds with the JSON, and
6. loops forever without the stack or the heap growing.
