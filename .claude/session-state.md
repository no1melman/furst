# Session Handoff

## What was worked on
Milestone 1 step 4 (EPICS 8.1 + 8.5, generic types in annotations; ADR-0010.2p, ADR-0010.3p) and step 5 (tree-sitter grammar in `tree-sitter-furst/`, plus flake outputs `furst`, `furstc`, `tree-sitter-furst`, `furst-nvim`, `templates.default`) are done. EPICS 6.7–6.12, 7.1–7.14, 8.1, 8.5 ticked; VERSION 0.88.0. Dual license MIT OR Apache-2.0 added. Everything was squash-merged to `main` as PR #5 (`390dabd`).

## Current state
- Worktree `main` on `feat/mvp-roadmap` @ `390dabd` (same as `main`, which is pushed); only this sign-off (tasks.md, session-state) is uncommitted. `feat/mvp-roadmap` is not pushed.
- Green: frontend 727, backend 92, integration 81, tree-sitter corpus 31.
- Mid-discussion: comment syntax (tasks.md "Before 6"). The proposal was given; the user hasn't answered yet.

## Next step
Get a yes/no on the comment-syntax proposal (`//`, reserved `///`, no block comments), write ADR-0015, implement in the lexer and the grammar. Then step 6: FFI core, starting with the parked "top-level values with effects" decision.

## Key decisions / constraints
- **Never add `Co-Authored-By: Claude`** (or any AI attribution) to commits; the user had it stripped from PR #5. `~/.claude/CLAUDE.md` is read-only (dotfiles); the user may add the rule there.
- `main` on GitHub only accepts squash-merged PRs (linear history, no direct push). Workflow: push a branch, open a PR, user squash-merges, then reset local `main` and `feat/mvp-roadmap` onto the squash commit (check the trees match first). The bare repo has no fetch refspec: use `git fetch origin main` + `FETCH_HEAD`.
- Roadmap reordered: tree-sitter was step 5; FFI is now 6; byte strings/arrays/slices are 7. Steps 6–7 must extend `tree-sitter-furst/grammar.js` (it mirrors the lexer by hand).
- Generics: the checker rejects type params, `<T>` lists, generic structs and every type application until EPICS 8.3–8.7; the frontend's first exceptions are `invalidOp` ICEs for unreachable generic cases.
- `nix/deps.json` needs `nix build .#furst.fetch-deps && ./result nix/deps.json` whenever a NuGet `PackageReference` changes.
- Unchanged: show every change as a diff and wait for a yes (all layers during a feature step; the user may say "just do it"), one design topic per message, ADRs immutable, rebase not merge, don't tick EPICS or bump VERSION without confirmation. Integration tests run inside `nix develop .#default`.
