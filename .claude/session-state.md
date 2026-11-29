# Session Handoff

## What was worked on
Finished Milestone 1 step 1: frontend-foundations items 4–6. Executables can call library functions (the backend had looked up the dotted name but declared the mangled one), and cross-file plus manifest types now reach inference: files lower serially in file order. Five lexer/parser fixes were made, each approved as a diff. A character the lexer can't match is now an error; before, the rest of the file was silently dropped. Also: the `_` wildcard, the camelCase error for `_` inside identifiers, `(f x).a.b`, and `()` parameters. The branch was rebased onto `feat/mvp-roadmap`, and the `foundations` branch and worktree were deleted.

## Current state
- Only worktree: `main` on `feat/mvp-roadmap` @ `caf0517`, not pushed. Green: backend 92, frontend 696 (1 skipped), integration 73.
- The remaining skipped test (private top-level value) waits for step 3.

## Next step
Milestone 1 step 2: `then` replaces `if`/`elif`/`else` (ADR-0012 §6, EPICS 7.12). Read ADR-0012 §6 and the `if` parsing (`IfKeyword` in `Parse/ExpressionParser.fs` `pIf`, keywords at `Tokenise/Parsers.fs` `qualifiedNameParser`), then propose the first change as a diff.

## Key decisions / constraints
- **Parser/lexer edits need approval:** show the exact diff, one sub-change at a time, and edit only after a yes.
- **Rebase, don't merge:** rebase the feature branch, then fast-forward.
- `()` as a parameter lexes as `(_: unit)`. `(e).x` needs the `.x` to touch the `)`. `_` inside any identifier is a lex error. Unlexable characters error as `file:line:col: unexpected character 'c'`.
- Literals don't take their type from context yet: `Math.wide 21` against `i64` is a type error, so write `i64 21` (ADR-0012.1p, Milestone 2).
- Unchanged from before: ADRs are immutable (`.Vp` amendments). The MVP is language primitives only. Don't tick EPICS boxes or bump VERSION (0.66.0) without confirmation: Epics 6 (structs) and 7 still await their ticks.
