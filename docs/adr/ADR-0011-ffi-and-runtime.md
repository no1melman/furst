# ADR-0011: Foreign Function Interface and Runtime Library

**Status:** Proposed
**Date:** 2026-11-27
**Context:** Calling C (libc) from Furst, raw pointers, the small runtime every Furst program links against
**Depends on:** ADR-0006 (allocation, `Align(Preserve)`), ADR-0012 (integer types)

---

## Context

The BCL's first modules (File, Net, Http) need the operating system: `open`, `read`, `write`, `close`, `socket`, `bind`, `listen`, `accept`. The heap (Epic 11) needs `malloc`/`free`. Panics need to print and exit. None of this can be written in Furst until Furst can call C.

The backend already links executables with `cc`, so libc is always present.

## Decision

### 1. `extern` declarations

```fsharp
extern write (fd: i32) (buf: RawPtr<u8>) (count: u64) : i64
extern "socket" cSocket (domain: i32) (kind: i32) (protocol: i32) : i32
```

- `extern name (params) : ret` declares a C function with the C calling convention. There is no body.
- Every parameter and the return type must be written. Nothing is inferred at the boundary.
- The optional string gives the C symbol name when it differs from the Furst name.
- Calls look like any other call: `write 1 buf 5UL`.
- The backend emits an LLVM `declare` and a direct `call`. No wrapper and no extra cost.
- `extern` functions can be `private`, which is how the BCL hides raw C calls behind safe functions.

### 2. Types allowed across the boundary

| Furst | C |
|---|---|
| `i8`…`i64`, `u8`…`u64` | `int8_t`…`uint64_t` (and `int`, `size_t`, `ssize_t` by width) |
| `float`, `double` | `float`, `double` |
| `bool` | `_Bool` (passed as `i8`) |
| `unit` (return only) | `void` |
| `RawPtr<T>` | `T*` |
| struct marked `[<Align(Preserve)>]` with only the types above | `struct` by pointer (`RawPtr<S>`) |

Anything else (refcounted values, `String`, `List`, sum types, closures) is a compile error at the `extern` declaration. Passing structs **by value** is deferred: C's by-value struct ABI differs per platform.

### 3. `RawPtr<T>`

An untracked machine pointer. No refcount, no `Drop`, no bounds. It exists so the BCL can wrap C safely, not for everyday code.

Operations live in the `Furst.Unsafe.RawPtr` module and are compiler intrinsics:

```fsharp
RawPtr.null ()               : RawPtr<T>      // T from context
RawPtr.isNull p              : bool
RawPtr.offset p n            : RawPtr<T>      // p + n * size of T
RawPtr.read p                : T
RawPtr.write p value         : unit           // the only mutation in the language
RawPtr.cast p                : RawPtr<U>      // U from context
RawPtr.sizeOf p              : u64            // size of the pointee type
```

Type arguments come from annotations and inference, since `<...>` isn't allowed in expressions (ADR-0010 §1): `let p : RawPtr<u8> = RawPtr.null ()`.

`RawPtr.write` breaks the "everything is immutable" rule (ADR-0004). It is confined to `Furst.Unsafe`, which BCL modules `open` explicitly. A compiler check that only libraries flagged `unsafe: true` in `furst.yaml` may open it is in Epic 12 but can be turned off during the MVP.

### 4. The runtime library (`furst_rt`)

A small C library linked into every executable:

```
runtime/
  include/furst_rt.h
  src/alloc.c        furst_alloc, furst_retain, furst_release (Epic 11)
  src/panic.c        furst_panic(msg, file, line, col): prints to stderr, exits 101
  src/args.c         argc/argv captured before main, read by the BCL
  src/start.c        C `main` → calls the Furst entry point → returns its i32
```

- Built by the backend's CMake as `libfurst_rt.a` and installed next to `furstc-backend` in `build/`.
- The backend passes it to `cc` automatically when linking executables. Library projects don't include it; the final executable does.
- Written in C for the MVP: it's small, and Furst can't express it yet. Pieces move into Furst as the language allows.
- **Panics** are for bugs (division by zero, failed bounds check, explicit `panic "msg"`), not expected errors. Expected errors are `Result` values (Epic 9). There is no unwinding and no catching.

### 5. Entry point and process arguments

Today `let main args = ...` must return `i32`, and `args` is unused. With the runtime:

- C `main(argc, argv)` in `start.c` stores the arguments and calls the Furst `main`.
- Until `String`/`List` exist (Epic 15), `args` is typed `unit`.
- After Epic 15, `args : List<String>`, built from `argv` by the BCL.

### 6. Platform

The MVP targets Linux on x86_64 and aarch64, through libc. BCL modules call POSIX functions. Windows support later means a second implementation of the BCL's OS layer, not changes to the language.

## Consequences

**Positive:**
- The BCL can be written in Furst on top of libc, with no C glue code per function.
- C calls cost the same as Furst calls.
- `RawPtr` and `extern` are clearly marked as unsafe and kept to the BCL.

**Negative:**
- A small C runtime is needed until Furst can express it.
- `RawPtr.write` is a hole in immutability. It is contained, not removed.
- No by-value struct passing to C. Some C APIs need small wrappers until it's added.

## Related ADRs
- ADR-0004: Memory ownership (`RawPtr` is outside it)
- ADR-0006: Allocation strategy (`furst_alloc`, `Align(Preserve)`)
- ADR-0012: Integer types, panics on division by zero
