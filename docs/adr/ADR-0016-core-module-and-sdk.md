# ADR-0016: Core Module and SDK

**Status:** Proposed
**Date:** 2026-12-11
**Related:** ADR-0008 (`lib` + `mod`), ADR-0011 §3 (`Furst.Unsafe` intrinsics), ADR-0007.1p §4 (`Slice` intrinsics), ADR-0013.1p §3 (pipes in the standard library), ADR-0010 (generics), [ADR audit chunk 11](../discussions/adr-audit-2026-11-28.md) (prelude), [step 7 log](../discussions/step7-byte-strings.md)

---

## Context

The built-ins (`RawPtr` operations, `ignore`, the conversions, and now `Slice.length` and `Unsafe.ptr`) are names only the compiler knows. ADR-0013.1p §3 already puts `|>` in a standard library written in Furst, and the roadmap puts the first libraries under `bcl/` in this repository. Nothing says where built-ins are declared, how the libraries reach a user's project, or what is visible without `open`.

This ADR records where that is going, so that each built-in added before then is named and shaped for its final home.

## Decision

### 1. Two libraries in this repository, written in Furst

- **Core module** (`lib Furst`): the language's built-ins. Compiler intrinsics are declared here, with bodies the compiler supplies; code written in Furst on top of them (`|>`) sits beside them. Every compiler and CLI ships with it, and every project depends on it without saying so.
- **Framework** (the BCL): `Console`, `File`, and later the library types (`String`, `List`, ...). It is what ADR-0003.1p §3 and ADR-0011.4p call the core library.

### 2. The SDK

The SDK is the `furst` CLI, the backend, the `furst_rt` runtime, the core module and the framework, versioned together.

### 3. `Furst` is opened in every file

`Slice.length s` and `Unsafe.ptr s` (ADR-0007.1p) need no `open`. Anything under `Furst.Unsafe` still needs `unsafe: true` (ADR-0011.1p), however it is reached.

### 4. Until the core module exists, the compiler supplies built-ins by full name

As it does for `Furst.Unsafe.RawPtr` today. Each built-in gets the full name it will have in the core module, so moving its declaration into a `.fu` file changes no user code.

### 5. Intrinsics may be generic before generics exist

An intrinsic declaration can have type parameters (`Slice<T>`) from the start: the compiler implements it and already type-checks generic intrinsic calls (`RawPtr.read : RawPtr<T> -> T`). A core function with a Furst body that would be generic is instead written once per type it is needed for, each copy marked `[<Cleanup(Reason = "...")>]`, until EPICS 8.3. Furst has no overloading, so the copies have different names; the attribute marks them for removal.

## Open

- Syntax of an intrinsic declaration.
- What `[<Cleanup>]` does: listed by the compiler, a warning, or a marker only.
- How the core module is linked into a project.
- One framework library or several (open in [modules-namespaces-bcl](../discussions/modules-namespaces-bcl.md)).

## Consequences

**Positive:**
- One place lists everything built in.
- A built-in added now already has its final name.

**Negative:**
- Until the core module exists, the compiler's list of built-ins is the only record of them.
- Furst-bodied copies, and their different names, until generics.
