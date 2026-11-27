# ADR-0012: Core Expressions and Control Flow

**Status:** Proposed
**Date:** 2026-11-27
**Context:** Booleans, comparisons, branching with `then`, integer widths, bitwise operations, explicit conversions, recursion as the only loop
**Depends on:** ADR-0002 (type system), ADR-0007 (no implicit coercion)

---

## Context

Furst today has `i32`/`i64`/`float`/`double` and `+ - *`. It can't branch, compare, divide or handle bytes. A UTF-8 codec needs `u8`, masks and shifts. A server needs an endless loop. All of these are standard F# features, so this ADR follows F# unless there's a reason not to.

## Decision

### 1. Primitive types

| Type | LLVM | Notes |
|---|---|---|
| `bool` | `i1` | `true`, `false` |
| `i8` `i16` `i32` `i64` | `i8`…`i64` | signed |
| `u8` `u16` `u32` `u64` | `i8`…`i64` | unsigned (only the instructions differ: `udiv`, `lshr`, `icmp ult`) |
| `float` | `float` | 32-bit (existing) |
| `double` | `double` | 64-bit (existing) |
| `char` | `i32` | a Unicode scalar value, `'a'`, `'\n'`, `'\u{1F600}'` |
| `unit` | `void` / no value | written `()` |

`String` stays reserved and becomes real in Epic 15 (ADR-0007).

### 2. Literals

F# suffixes, plus hex and binary:

```fsharp
42      // i32          42L    // i64
42y     // i8           42s    // i16
42uy    // u8           42us   // u16
42u     // u32          42UL   // u64
0xFF    0b1010_0000     1_000_000    // any integer type with a suffix: 0xFFuy
3.14    // double       3.14f  // float
'a'     // char
```

A literal without a suffix is always `i32` or `double`. No polymorphic literals (ADR-0010 §9). An out-of-range literal (`300uy`) is a compile error.

### 3. Operators and precedence

Lowest to highest, all left-associative unless noted:

| Level | Operators | Types |
|---|---|---|
| 0 | `then` … `|` | branching (§6) |
| 1 | `\|\|` | `bool` (short-circuit) |
| 2 | `&&` | `bool` (short-circuit) |
| 3 | `=` `<>` `<` `>` `<=` `>=` | same type both sides, gives `bool` |
| 4 | `\|\|\|` `^^^` | integers |
| 5 | `&&&` | integers |
| 6 | `<<<` `>>>` | integer, shift amount same type |
| 7 | `+` `-` | numeric |
| 8 | `*` `/` `%` | numeric |
| 9 | unary `-`, `not`, `~~~` | |
| 10 | function application | |

- User-defined operators keep their existing lowest-precedence slot (EPICS 6.5) until precedence declarations are decided.
- `>>>` is a logical shift on unsigned types and an arithmetic shift on signed ones (as in F#).
- `=` in expression position is equality. In `let x = ...` it is binding. The parser already knows which it is from position.
- After Epic 10 these operators resolve through traits (ADR-0010 §7). Until then they are built into the type checker for primitive types.

### 4. Arithmetic edge cases

- **Overflow wraps** (two's complement), as in F# unchecked arithmetic. Checked arithmetic can come later as BCL functions.
- **Division or remainder by zero panics.** The compiler emits a check before `sdiv`/`udiv`/`srem`/`urem`. Until the runtime exists (Epic 12) the panic is `llvm.trap`. After that it calls `furst_panic` with the source location.
- **Shifts by ≥ bit width** are masked to the width (as in F# and C#), not undefined.

### 5. Conversions

No implicit conversions (ADR-0007). Each primitive type name is also a conversion function:

```fsharp
let n = 300
let b = u8 n        // 44 (truncates)
let w = i64 b       // 44
let d = double n    // 300.0
let c = char 65     // 'A'
let i = i32 'A'     // 65
```

Integer-to-integer conversions truncate or extend (sign- or zero-extend by the source type). Float-to-integer conversions truncate toward zero and saturate at the type's limits instead of LLVM's undefined behaviour (`fptosi.sat`).

### 6. Branching: `then`

Furst has one branching construct. There is no `if`/`elif`/`else` and no `match … with`. `expr then arms` matches `expr` against its arms.

**Bool shorthand.** If no arm has `->`, the expression before `then` must be a `bool`. The first branch runs when it's true, and the branch after `|` runs when it's false:

```fsharp
let isSomething = a < b then lessThan | moreThan

let abs x = x < 0 then -x | x
```

**Chains.** The false branch takes everything to its right, so chains read top to bottom:

```fsharp
let sign n =
    n < 0 then -1
    | n = 0 then 0
    | 1
```

That is `n < 0 then -1 | (n = 0 then 0 | 1)`.

**Full arms.** As soon as an arm has `->`, every arm is a pattern (Epic 9), with `when` guards and exhaustiveness checking:

```fsharp
let name = user then
    | Some u -> u.name
    | None -> "anon"

let describe n = n then
    | 0 -> "zero"
    | n when n < 0 -> "negative"
    | _ -> "positive"
```

The first `|` is optional on a single line: `opt then Some v -> v | None -> 0`. Shorthand and pattern arms can't be mixed in one `then`.

**Unit without a false branch.** `verbose then printLine "starting"` is allowed only when the branch has type `unit`. The whole expression is then `unit`.

**Rules:**
- `then` has the lowest precedence of any operator, so in `a + b < c then …` the condition is `a + b < c`.
- All branches must have the same type.
- A nested `then` inside an arm needs parentheses or its own indented block (the same rule F# has for nested `match`).
- A bool `then` compiles to LLVM basic blocks and a `phi`. Pattern arms compile to a decision tree (Epic 9).
- `with` is not a branching keyword. It is kept for record copy-and-update (`{ p with x = 1 }`) if that is added.

### 7. Recursion is the loop

Furst is immutable (ADR-0004), so there are no `for`/`while` loops that mutate counters. Repetition is recursion, and the compiler guarantees it doesn't grow the stack when the recursive call is in tail position.

```fsharp
let rec sumTo acc n =
    n = 0 then acc
    | sumTo (acc + n) (n - 1)          // tail call: compiled to a jump

let rec isEven n = n = 0 then true | isOdd (n - 1)
and isOdd n = n = 0 then false | isEven (n - 1)
```

- **`let rec`** is required for a function to call itself, and **`and`** for mutual recursion (F#). Without `rec`, the name isn't in scope inside its own body, which matches the declaration-order rule from ADR-0008.
- **Self tail calls are guaranteed.** A call to the function itself in tail position compiles to a jump back to the function's start. This doesn't depend on LLVM optimisation levels, so it holds at `-O0` too.
- **Other tail calls** (mutual recursion, calls to other functions) are marked `tail` for LLVM. This is best effort in the MVP. Guaranteed mutual tail calls (`musttail`) can come later.
- Tail position: the last expression of a body, and every branch or arm of a `then` in tail position.

`for`/`while` sugar over recursion can be added later if the BCL shows it's needed.

### 8. Sequencing and `unit`

```fsharp
let main args =
    printLine "starting"        // unit-typed expression, value discarded
    let result = compute 10
    result
```

A non-final expression in a body must have type `unit`. Using a non-`unit` value as a statement is a compile error ("value is discarded; use `ignore`"), as an F# warning would be but stricter. `ignore` is a built-in function from any type to `unit`.

## Consequences

**Positive:**
- Enough to write byte-level code (UTF-8, binary protocols) and branching logic.
- Loops can't overflow the stack in the common case, even in debug builds.
- Familiar to F# users: same operators and suffixes. One branching construct (`then`) instead of F#'s separate `if` and `match`.

**Negative:**
- F#'s triple-character bitwise operators (`&&&`) are verbose. That's the cost of staying with F#.
- Division needs an extra compare-and-branch for the zero check (cheap, and predictable for the CPU).
- No guaranteed general tail calls in the MVP. Mutually recursive loops that run for a long time can still overflow.

## Related ADRs
- ADR-0002: Type system
- ADR-0007: No implicit coercion
- ADR-0010: Operators as traits (§7)
- ADR-0011: Runtime (`furst_panic`)
