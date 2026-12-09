# ADR-0015: Comments Are Single Isolated Lines

**Status:** Proposed
**Date:** 2026-12-09
**Context:** Comment syntax
**Related:** ADR-0014 (style is enforced)

---

## Context

The lexer has no comment syntax and rejects `//`. Furst prefers self-documenting code: names, types and small functions carry the meaning. Comments should be rare notes, not prose blocks or disabled code.

## Decision

1. **Syntax:** `//` starts a comment that runs to the end of the line.
2. **Own line only:** a comment is the only thing on its line. A comment after code on the same line (`let x = 1 // note`) is a compile error.
3. **Isolated:** the nearest non-blank line above and below a comment must be code. Blank lines do not separate comments, so two comments with only blank lines between them are a compile error. The first and last line of a file are not surrounded by code, so a comment there is a compile error.
4. **No block comments.** `(* *)` would also clash with the `(*)` operator name.
5. **`///` is reserved:** a line starting with `///` is a compile error until documentation is designed (parked).
6. **Layout:** comment lines are ignored by the offside rule; they do not open or close blocks.

## Consequences

**Positive:**
- Comments stay short notes; explanations go into names and types.
- No commented-out code blocks.
- Documentation design is left open.

**Negative:**
- No licence headers or multi-line explanations in source files.
- Examples in earlier ADRs use consecutive `//` lines; they are illustrative and not valid Furst under this rule.
- The tree-sitter grammar accepts any `//` line as a comment; the adjacency and trailing rules are checked only by the compiler.
