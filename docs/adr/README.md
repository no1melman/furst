# Architecture Decision Records

Documents significant architectural decisions for Furst language compiler.

## Format

Each ADR follows structure:
- **Status:** Proposed | Accepted | Deprecated | Superseded
- **Date:** Decision date
- **Context:** Problem being solved
- **Decision:** What was chosen and why
- **Consequences:** Trade-offs and implications

## Immutability rule

**ADRs are immutable. Never edit an existing ADR's text.**

**Accepted ADRs** change in one of two ways:
- **Amendment:** a new file `ADR-000N.V-<slug>.md` (e.g. `ADR-0004.1-recursive-types.md`), where `V` counts amendments to ADR-000N. It quotes the section it changes, states the change and why, and has its own Status and Date.
- **Supersession:** a new ADR with the next number, stating `Supersedes: ADR-000N`.

**Proposed ADRs** take proposed amendments: `ADR-000N.Vp-<slug>.md` (e.g. `ADR-0006.1p-arena-first-mvp.md`). To accept, review the ADR together with all its `.Vp` files, check they still make sense as one, and **collapse them into a single `ADR-000N`** with Status Accepted. The `.Vp` files are then removed (git keeps the history).

Amendments and supersessions are listed in the index below next to the ADR they change.

## Index

| ADR | Title | Status | Date |
|-----|-------|--------|------|
| [ADR-0001](ADR-0001-symbol-tracking.md) | Symbol Tracking and Function Call Validation | Proposed | 2026-02-27 |
| [ADR-0002](ADR-0002-type-system.md) | Algebraic Type System and Type Inference | Proposed | 2026-02-27 |
| [ADR-0002.1p](ADR-0002.1p-result-error-first.md) | ↳ `Result<E, T>`, Error First | Proposed | 2026-11-28 |
| [ADR-0002.2p](ADR-0002.2p-distinct-types.md) | ↳ Distinct Types Instead of Aliases | Proposed | 2026-11-28 |
| [ADR-0003](ADR-0003-async-task-scheduler.md) | Async Runtime and Task Scheduler | Proposed | 2026-03-23 |
| [ADR-0003.1p](ADR-0003.1p-mvp-m1-green-threads.md) | ↳ Cooperative M:1 Green Threads for the MVP | Proposed | 2026-11-28 |
| [ADR-0004](ADR-0004-memory-ownership.md) | Memory Ownership Model | Proposed | 2026-03-24 |
| [ADR-0004.1p](ADR-0004.1p-recursive-types.md) | ↳ Recursive Types Use Explicit `Ptr<T>` | Proposed | 2026-11-28 |
| [ADR-0004.2p](ADR-0004.2p-mvp-ownership.md) | ↳ Ownership in the MVP | Proposed | 2026-11-28 |
| [ADR-0005](ADR-0005-resource-management.md) | Resource Management (Drop + use) | Proposed | 2026-03-24 |
| [ADR-0005.1p](ADR-0005.1p-use-is-mandatory.md) | ↳ `use` Is Mandatory for Resources | Proposed | 2026-11-28 |
| [ADR-0005.2p](ADR-0005.2p-scope-owned-resources.md) | ↳ Scope-Owned Resources, `use` as a Pin | Proposed | 2026-11-28 |
| [ADR-0006](ADR-0006-allocation-strategy.md) | Allocation Strategy | Proposed | 2026-03-24 |
| [ADR-0006.1p](ADR-0006.1p-arena-first-mvp.md) | ↳ Arena-First Allocation for the MVP | Proposed | 2026-11-28 |
| [ADR-0006.2p](ADR-0006.2p-arena-lifetime-tree.md) | ↳ Arena Lifetime Tree and Structured `green` | Proposed | 2026-11-28 |
| [ADR-0007](ADR-0007-string-collection-types.md) | String and Collection Types | Proposed | 2026-03-24 |
| [ADR-0007.1p](ADR-0007.1p-byte-string-literals.md) | ↳ Byte String Literals | Proposed | 2026-11-28 |
| [ADR-0007.2p](ADR-0007.2p-collection-primitives-only.md) | ↳ Collection Primitives Only | Proposed | 2026-11-28 |
| [ADR-0007.3p](ADR-0007.3p-element-access-falls-back.md) | ↳ Element Access Falls Back, Never Panics (also amends ADR-0011 §4) | Proposed | 2026-12-11 |
| [ADR-0007.4p](ADR-0007.4p-slices-of-stack-arrays-are-local.md) | ↳ Slices of Stack Arrays Are Local, `copy` on Slices (also amends ADR-0004 "Ownership rules") | Proposed | 2026-12-16 |
| [ADR-0007.5p](ADR-0007.5p-array-building-and-ranges.md) | ↳ Building Arrays, Ranges and Sub-Slices | Proposed | 2026-12-16 |
| [ADR-0007.6p](ADR-0007.6p-no-tail-marks-when-sharing-the-frame.md) | ↳ No Tail Marks When Sharing the Frame | Proposed | 2026-12-17 |
| [ADR-0008](ADR-0008-module-system.md) | Module System (lib + mod) | Accepted | 2026-03-27 |
| [ADR-0009](ADR-0009-monadic-ast-parsing.md) | Monadic AST Parsing | Accepted | 2026-03-28 |
| [ADR-0010](ADR-0010-generics-and-traits.md) | Generics and Traits | Proposed | 2026-11-27 |
| [ADR-0010.1p](ADR-0010.1p-type-parameter-names.md) | ↳ Type Parameter Names (also replaces `'a` in ADR-0002, ADR-0008) | Proposed | 2026-11-28 |
| [ADR-0010.2p](ADR-0010.2p-function-type-shape.md) | ↳ Function Type Shape in Inference (`TFun` stays a param list until Epic 13) | Proposed | 2026-12-09 |
| [ADR-0010.3p](ADR-0010.3p-type-holes.md) | ↳ Type Holes (`List<_>`; also extends ADR-0014.1p §2) | Proposed | 2026-12-09 |
| [ADR-0011](ADR-0011-ffi-and-runtime.md) | Foreign Function Interface and Runtime Library | Proposed | 2026-11-27 |
| [ADR-0011.1p](ADR-0011.1p-unsafe-gate-covers-extern.md) | ↳ The `unsafe` Gate Covers `extern` | Proposed | 2026-11-28 |
| [ADR-0011.2p](ADR-0011.2p-extern-stays-in-its-project.md) | ↳ `extern` Stays in Its Project (also amends ADR-0008 "Visibility") | Proposed | 2026-12-10 |
| [ADR-0011.3p](ADR-0011.3p-rawptr-typing.md) | ↳ `RawPtr<T>` Typing Rules | Proposed | 2026-12-10 |
| [ADR-0011.4p](ADR-0011.4p-io-wrappers.md) | ↳ I/O Wrappers, One Runtime per Target | Proposed | 2026-12-10 |
| [ADR-0011.5p](ADR-0011.5p-errors-at-the-boundary.md) | ↳ Errors at the Boundary, No User Panics | Proposed | 2026-12-11 |
| [ADR-0012](ADR-0012-core-expressions.md) | Core Expressions and Control Flow | Proposed | 2026-11-27 |
| [ADR-0012.1p](ADR-0012.1p-literal-inference-and-minus-spacing.md) | ↳ Literal Inference and Minus Spacing (also amends ADR-0010 §9) | Proposed | 2026-11-28 |
| [ADR-0012.2p](ADR-0012.2p-top-level-values-are-constants.md) | ↳ Top-Level Values Are Constants | Proposed | 2026-12-09 |
| [ADR-0013](ADR-0013-closures.md) | First-Class Functions and Closures | Proposed | 2026-11-27 |
| [ADR-0013.1p](ADR-0013.1p-frontend-simplifier-and-inline.md) | ↳ Frontend Simplifier, `[<Inline>]`, Pipe in the Standard Library | Proposed | 2026-11-28 |
| [ADR-0014](ADR-0014-style-is-enforced.md) | Style Is Part of the Language | Proposed | 2026-11-28 |
| [ADR-0014.1p](ADR-0014.1p-no-underscores-wildcard.md) | ↳ No Underscores in Identifiers, `_` Is the Wildcard | Proposed | 2026-11-28 |
| [ADR-0015](ADR-0015-comments.md) | Comments Are Single Isolated Lines | Proposed | 2026-12-09 |
| [ADR-0015.1p](ADR-0015.1p-slash-slash-operator.md) | ↳ `//` After Code Is an Operator | Proposed | 2026-12-09 |
| [ADR-0016](ADR-0016-core-module-and-sdk.md) | Core Module and SDK | Proposed | 2026-12-11 |
