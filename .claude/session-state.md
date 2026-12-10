# Session Handoff

## What was worked on
Reviewed the three step 6 groundwork commits (comments, multi-row `let` values, top-level constants): they match their ADRs. The review found that rows indented under an expression, `open`, `lib` or `struct` row were silently dropped; that is now an error (`bbe81a7`). It also found that the draft ADR-0011.2p conflicted with ADR-0010 §4, so it was reworded; it is now written and also amends ADR-0008.

## Current state
- `feat/mvp-roadmap` is ahead of `main` (`390dabd`), not pushed.
- Green: frontend 755, integration 81 (run on a scratch copy with the fix), backend 92, tree-sitter corpus. nvim comment indent and `gcc` checked headless.
- `build/` was published before `bbe81a7`: run `./dev.sh publish` before using it.
- No `extern` code written yet.

## Next step
Bring the `extern` diff, syntax first (lexer, parser, tree-sitter), with the `unsafe: true` gate in the same slice (12.1, 12.2, 12.8; first test `getpid`). ADR-0011.2p is written: an `extern` can't be named outside its project. After that `RawPtr<T>` intrinsics, then the `furst_rt_*` wrappers.

## Key decisions / constraints
- Only `let` and `mod` rows open a block. Deeper-indented `|` rows are an error too; allowing them is still under "Assess later".
- Comments: `//` on its own line, one line, code above and below; `///` is an error. `//` after code is a definable operator. Documentation is parked: the user prefers self-documenting code and wants something new.
- `extern` plumbing: `Compiler.compileFiles` takes no project settings beyond `libRoot`, so the flag must be threaded from `ProjectConfig` through `BuildCommand.run`. Single files and `furstp` have no `furst.yaml`.
- Show every change as a diff and wait for a yes; one design topic per message; ADRs immutable (amend with `.Np`); rebase, not merge; don't tick EPICS or bump VERSION without confirmation.
- **Never add `Co-Authored-By: Claude`** or any AI attribution to commits.
- Commits since `737a259` have an empty author email (`user.email` is blank in `~/.config/git/config`); raised with the user, no answer yet.
- `main` on GitHub only takes squash-merged PRs: push a branch, open a PR, the user merges, then reset local `main` and `feat/mvp-roadmap` onto the squash commit (check the trees match first). The bare repo has no fetch refspec: `git fetch origin main` + `FETCH_HEAD`.
- Every syntax change must also update `tree-sitter-furst/` (`nix develop .#treesitter -c ./dev.sh ts-test`). A `PackageReference` change needs `nix/deps.json` regenerated.
- Integration tests use `build/furst`: run `./dev.sh publish` first, inside `nix develop .#default`.
