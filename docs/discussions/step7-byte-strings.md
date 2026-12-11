# Step 7: byte strings (EPICS 12.10, ADR-0007.1p)

One topic at a time. Decided items move to the bottom with the answer.

## Open

- [ ] 2. Element access syntax: `s[i]` (ADR-0007) or an intrinsic function first

## Decided

- [x] 1. `b"..."` is one line; a line break before the closing `"` is a compile error, written `\n` instead. Multi-line text waits for triple-quoted literals (`"""..."""`), parked in `tasks.md`. `"..."` will be the UTF-8 `String`; `b"..."` is bytes, ASCII-only when unescaped, any byte through `\xHH` (user, 2026-12-11)
