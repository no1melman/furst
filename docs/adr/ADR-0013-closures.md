# ADR-0013: First-Class Functions and Closures

**Status:** Proposed
**Date:** 2026-11-27
**Context:** Functions as values, lambdas, partial application, closures that capture variables
**Depends on:** ADR-0004 (ownership of captured values), ADR-0010 (generics), Epic 11 (heap)

---

## Context

Today every call names its function directly (`FunctionCall.name` in the `.fso`). Nested functions are lambda-lifted: captured variables become extra parameters, and calls are rewritten to pass them. That works only while the nested function is called directly in its own scope.

The BCL needs functions as values: `List.map f xs`, `Option.bind`, an HTTP server taking a `Request -> Response` handler.

## Decision

### 1. Syntax

```fsharp
let twice (f: i32 -> i32) x = f (f x)          // function-typed parameter

twice (fun x -> x + 1) 5                        // lambda
twice inc 5                                     // named function as a value

let add a b = a + b
let add5 = add 5                                // partial application: i32 -> i32

let makeAdder n = fun x -> x + n                // returns a closure capturing n
```

- Function types are curried and right-associative: `i32 -> i32 -> i32` is `i32 -> (i32 -> i32)`.
- `fun params -> body` is a lambda. A multi-line body is indented under it.
- Applying a function to fewer arguments than it takes is partial application, and gives a function value.

### 2. Representation

A function value is two words:

```
┌──────────────┬──────────────┐
│ code pointer │ env pointer  │   env: refcounted heap block, or null
└──────────────┴──────────────┘
```

- The code takes the env pointer as a hidden first argument, then its real arguments.
- A **named top-level function used as a value** gets a small adapter with that signature and a null env. No allocation.
- A **lambda or partial application** allocates an env block holding its captured values (refcounted, ADR-0004), and its code reads them from there.
- Calling a function value is an indirect call through the code pointer, passing the env.

### 3. Keep direct calls direct

Closure conversion is only for values that escape. These stay as they are today:

- Calls to known named functions: direct call, no env.
- Nested functions that are only called directly in scope: lambda-lifted (existing behaviour), no allocation.
- Full application of a known function is never turned into a closure.

After monomorphisation (ADR-0010 §4), a generic function receiving a known lambda can be inlined by LLVM, so `List.map (fun x -> x + 1)` usually costs the same as a hand-written loop.

### 4. Capture and ownership

Follows ADR-0004 and memory.md §3:

- A closure that only lives within the current scope **borrows** what it captures: no refcount change.
- A closure that **escapes** (returned, stored, passed to something that keeps it) takes a refcount on each heap value it captures, or a copy of each stack value.
- Captured values are immutable, so sharing is always safe.

### 5. Arity and over-application

Functions keep their declared arity. `add 1 2` with `add a b` is one direct call, not two nested calls. When a function value is applied to more arguments than its arity (e.g. `makeAdder 1 2`), the compiler splits the call: apply the first group, then call the result with the rest.

## Consequences

**Positive:**
- `map`/`filter`/`fold` and handlers can be written as in F#.
- Ordinary direct calls cost nothing extra.
- Matches the refcount model: captured values are counted like any other value.

**Negative:**
- Escaping closures allocate.
- Calls through function values are indirect unless inlining removes them.
- Function values are two words wide, so every place that stores them needs that layout.

## Related ADRs
- ADR-0004: Memory ownership (capture rules)
- ADR-0010: Generics (monomorphising generic higher-order functions)
