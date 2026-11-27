# ADR-0010: Generics and Traits

**Status:** Proposed
**Date:** 2026-11-27
**Context:** Parametric polymorphism, trait (type contract) system, operator dispatch, door left open for higher-kinded types
**Depends on:** ADR-0002 (type system), ADR-0004 (ownership: `own` at trait boundaries)
**Amends:** ADR-0002 type representation (§2 below replaces its `TApp of string * Type list`)

---

## Context

Inference today (`Check/TypeInference.fs`) is Algorithm W without generalisation. A function's type is fixed by its first use, so `let id x = x` can't be used at two types. There is no type application, so `List<i32>` can't even be represented.

Epics 8–16 need:
- generic types: `Option<T>`, `Result<E, T>`, `List<T>`, `Ptr<T>`, `Map<K, V>`
- generic functions: `List.map`, `Option.defaultValue`
- traits: `Drop` (ADR-0005), `Copyable` (ADR-0004), operators over user types, `Eq`/`Ord`/`Hash` for maps

EPICS Epic 7 required "zero runtime cost" resolution and adding contracts to existing types after the fact.

## Decision

### 1. Generic syntax

Angle brackets, as the other ADRs already use (`Ptr<T>`, `List<T>`):

```fsharp
struct Pair<A, B> {
    first: A
    second: B
}

let swap (p: Pair<A, B>) : Pair<B, A> = Pair { first = p.second; second = p.first }

let identity<T> (x: T) : T = x        // explicit type params: optional
let identity x = x                    // same thing, fully inferred
```

- A type parameter is an identifier starting with an uppercase letter, used in a signature, that is not a known type. `swap` declares `A` and `B` implicitly.
- Explicit `<T>` after the function name is allowed for documentation or to name a type the body refers to.
- `<` and `>` are only read as generic brackets in **type position** (after `:`, inside `type` declarations, after a function name in a definition). In expressions they stay comparison operators. This avoids C#'s `a < b > (c)` ambiguity.

### 2. Type representation (curried)

```fsharp
type InferType =
    | TVar of TypeVar
    | TCon of string                  // i32, bool, List, Option, Result
    | TApp of InferType * InferType   // one type applied to one argument
    | TFun of InferType * InferType

// List<i32>          = TApp (TCon "List", TCon "i32")
// Result<String,i32> = TApp (TApp (TCon "Result", TCon "String"), TCon "i32")
```

The head of an application can be any type, including a type variable. That costs nothing now and is the only change that keeps higher-kinded types possible (§8). Primitives become `TCon` values.

The type environment records each constructor's **arity** (`List: 1`, `Result: 2`). This drives "List expects 1 type argument" errors and is the seed of kind checking.

### 3. Let-polymorphism

Standard HM generalisation:

- **Type schemes:** `∀T. T -> T`. The environment maps names to schemes, not types.
- **Generalise** at top-level `let` and at local `let` bindings whose value is a function (the value restriction: plain values like `let x = []` are not generalised).
- **Instantiate** a scheme with fresh variables at every use.
- **Annotations win:** if a signature is written, it is checked, not inferred.
- **Recursion:** `let rec` binds the name monomorphically inside its own body (no polymorphic recursion, see §4).

### 4. Compilation: monomorphisation in the frontend

Generics never reach the backend. After inference, the frontend:

1. starts from the entry point (executables) or all public non-generic functions (libraries),
2. walks calls, and for every generic function used at concrete types emits one specialised copy,
3. names copies by mangling the type arguments: `List.map$i32$String`,
4. writes only concrete functions and concrete types into the `.fso`.

The backend stays as it is: it already expects every type to be concrete.

**Polymorphic recursion** (a generic function calling itself at a bigger type, e.g. `Nested<List<T>>`) would make this loop forever. It is a **compile error** for now: "polymorphic recursion is not supported".

**Generics across libraries.** A library can't know which instantiations its users need. So a library's `.fsi` manifest carries the **typed AST of every public generic function and type** (a new `GenericDefs` section, serialised with the same proto). The consuming project instantiates them in its own compilation unit. Instantiations use `linkonce_odr` linkage so duplicates from different libraries merge at link time.

### 5. Traits

Keyword `trait`, implementation `impl ... for` (already used by ADR-0005 and the memory discussion):

```fsharp
trait Eq =
    eq (self) (other: Self) : bool
    notEq (self) (other: Self) : bool = not (eq self other)   // default method

trait Ord requires Eq =
    compare (self) (other: Self) : Ordering

impl Eq for Point =
    eq (self) (other) = self.x = other.x && self.y = other.y
```

- **`Self`** is the implementing type. `(self)` marks the receiver parameter.
- **Ownership** (ADR-0004): trait methods borrow `self` by default. `own self` takes ownership. This is the one place ownership is written explicitly, since the compiler can't see an implementation's body from a generic caller.
- **Default methods:** a method with a body in the trait is a default. An impl may override it.
- **Superclasses:** `requires Eq` means every `Ord` type must also be `Eq`, and `where T : Ord` also gives access to `eq`.
- **Calling:** trait methods are functions in scope, called like any other function: `eq a b`, or qualified `Eq.eq a b`. No dot-method syntax (F#-style, keeps one way to call things). If two traits in scope have the same method name, it must be qualified.
- **Generic impls:** `impl Eq for List<T> where T : Eq = ...`.

### 6. Constraints on generic functions

```fsharp
let max (a: T) (b: T) : T where T : Ord =
    if compare a b = Greater then a else b

let contains (x: T) (xs: List<T>) where T : Eq = ...
```

- `where T : Trait` (several separated by `,`: `where T : Eq, K : Hash`).
- **Constraints are inferred** when no signature is given: using `eq` on a `T` adds `T : Eq` to the function's scheme. Top-level functions in libraries should still spell them out (ADR-0002's "annotations at top level" guidance).
- **Resolution:** after monomorphisation every `T` is concrete, so each trait method call resolves to exactly one impl at compile time. It is a direct call (and is usually inlined). No vtables and no dictionaries: zero runtime cost, as Epic 7 required.
- **Missing impl:** compile error at the call site that fixed the type: "`Point` does not implement `Ord` (required by `max`)".

### 7. Coherence and operators

**Coherence (orphan rule).** An `impl Trait for Type` is allowed only in the library that defines `Trait` or the library that defines `Type`. This allows adding *your* traits to third-party types and third-party traits to *your* types (Epic 7.5), and rules out two libraries supplying conflicting impls. There is at most one impl per (trait, type) pair. Overlapping generic impls (`impl Eq for List<T>` and `impl Eq for List<i32>`) are an error.

**Operators are trait methods.** The standard set:

| Operator | Trait | Method |
|---|---|---|
| `+` `-` `*` `/` `%` | `Add` `Sub` `Mul` `Div` `Rem` | `add` … `rem` (`Self -> Self -> Self`) |
| unary `-` | `Neg` | `neg` |
| `=` `<>` | `Eq` | `eq`, `notEq` |
| `<` `>` `<=` `>=` | `Ord` | `compare` (operators are defaults built on it) |
| `&&&` `\|\|\|` `^^^` `<<<` `>>>` `~~~` | `Bits` | `band` … `bnot` |

- Primitives have built-in impls. The backend still sees a plain `add`/`fadd`/`icmp` instruction, because after resolution the frontend writes a primitive operation, not a call.
- No implicit conversions (ADR-0007). `i32 + i64` is a type error.
- **User operators** (Epic 6.4 `let (<+>) a b = ...`) stay as plain functions. A user operator can be used generically by giving it a trait-constrained signature.

**Built-in derivable traits.** `Copyable` and `Drop` are generated automatically for structs and sum types (ADR-0004/0005). `Eq`, `Ord`, `Hash` and `Show` can be derived on request:

```fsharp
[<Derive(Eq, Hash)>]
struct Point {
    x: i32
    y: i32
}
```

### 8. Higher-kinded types: deferred, but kept possible

Functor/Applicative/Monad (old Epic 7.3) need type variables of kind `* -> *`. They are **not built for the MVP**. These constraints keep them possible later and cheap to back out:

1. **Curried type representation** (§2). Already decided.
2. **Arity in the type environment** (§2). Becomes the kind checker's input.
3. **The parser accepts more than the checker allows.** `f<a>` with `f` a type variable, and `impl Trait for List` with a bare constructor, both parse. The checker rejects them with "higher-kinded types are not supported yet". That one check is the switch.
4. **Monomorphisation** (§4) works unchanged for higher-kinded code.
5. **The type parameter you map over goes last.** `Result<E, T>`, `Map<K, V>`. This is the one decision that's hard to reverse later, so it is fixed now.
6. **The operator names `>>=`, `<$>`, `<*>` are reserved.** The standard library defines them per type now (`Option.bind`, `List.map`). A later `Monad` trait takes over the same names, so user code is the same before and after.
7. **Concrete functions underneath.** `Option.bind` stays a plain function. A future `impl Monad for Option` only forwards to it, so removing HKTs is deleting traits and impls, not rewriting.
8. **Behind a flag** when built: `experimental: [hkt]` in `furst.yaml`.

### 9. Deferred

- **Associated types** (`trait Iterator = type Item ...`). The MVP uses concrete `List`/`Slice`. Add when `Iterator` is needed.
- **Dot-method syntax** (`p.eq q`). Revisit after the BCL shows whether free functions read badly.
- **Trait objects / dynamic dispatch** (`List<dyn Show>`). Not needed for the MVP. Would need vtables and conflicts with "no hidden costs", so it would be explicit if added.
- **Polymorphic number literals.** `1` is always `i32` (ADR-0012 literal suffixes for the rest).

## Consequences

**Positive:**
- Generic and trait code costs nothing at runtime. After monomorphisation the backend sees only concrete code.
- The backend doesn't change for generics.
- Operators work on user types (`Vector + Vector`) with the same rules as primitives.
- HKTs can be added later without breaking user code.

**Negative:**
- Binary size and compile time grow with the number of instantiations (as in Rust and C++).
- Libraries ship typed ASTs for generic code, so the `.fsi` format grows.
- No polymorphic recursion (rarely needed).
- The orphan rule sometimes forces a wrapper type.

## Implementation order

See EPICS.md Epic 8 (generics) and Epic 10 (traits).

## Related ADRs
- ADR-0002: Type system (this amends its type representation)
- ADR-0004: Memory ownership (`own self`, `Copyable`)
- ADR-0005: Resource management (`Drop`)
- ADR-0012: Core expressions (operators, literals)
