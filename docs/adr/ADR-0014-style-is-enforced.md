# ADR-0014: Style Is Part of the Language

**Status:** Proposed
**Date:** 2026-11-28
**Context:** Naming and formatting conventions
**Related:** ADR-0010.1p (type parameter names rely on enforced naming)

---

## Context

Most languages leave style to guides and optional linters, which leads to arguments, per-project configuration and inconsistent code. Furst aims to be explicit but helpful: if there is one right way to write something, the compiler should know it.

## Decision

**There is no style guide separate from the compiler.** Every style rule is either a compile error or applied automatically by the toolchain. There are no style options and no per-project configuration.

Decided so far:

- **Type names** are PascalCase, with acronyms written as words: `TlsConfig`, `HttpRequest`, `JsonValue`. `TLSConfig` is a compile error.
- **Type parameter names** follow ADR-0010.1p.

## Open

To be decided (ADR audit, follow-up chunks):

- Naming for functions, values, modules and constants (camelCase? PascalCase modules?), and whether `_` is allowed inside identifiers at all.
- Formatting: does `furst build` rewrite source into the canonical format, or fail on unformatted code with `furst fmt` to fix it?

## Consequences

**Positive:**
- All Furst code looks the same; no style debates or configuration.
- Naming rules can carry meaning (ADR-0010.1p).

**Negative:**
- No escape hatch for teams with other preferences.
- C names that break the rules need `extern "c_name"` renaming (ADR-0011 §1).
