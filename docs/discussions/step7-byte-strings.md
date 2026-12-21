# Step 7: byte strings (EPICS 12.10, ADR-0007.1p)

One topic at a time. Decided items move to the bottom with the answer.

## Open

None.

## Decided

- [x] 1. `b"..."` is one line; a line break before the closing `"` is a compile error, written `\n` instead. Multi-line text waits for triple-quoted literals (`"""..."""`), parked in `tasks.md`. `"..."` will be the UTF-8 `String`; `b"..."` is bytes, ASCII-only when unescaped, any byte through `\xHH` (user, 2026-12-11)
- [x] 3. `Slice<T>` is built in like `RawPtr<T>`, usable anywhere without `unsafe: true`: bounds-checked access keeps it safe. Only `Unsafe.ptr` is gated. `Slice<unit>` is an error (no size). A slice can't cross into C; pass `Unsafe.ptr` and the length. `=` on slices is a type error; comparing contents is a library function (user, 2026-12-11)
- [x] 4. `Slice.length` returns `i64`, as `RawPtr.offset` takes and `furst_rt_read`/`write` return. Same slice size either way (`{ ptr, i32 }` pads to 16 bytes), no cap at 2 GiB, `length - 1` on an empty slice is `-1`, not a huge number (user, 2026-12-11)
- [x] 5. Built-ins head for a core module shipped with the compiler, in an SDK with the framework: ADR-0016. `Slice.length` is `Furst.Slice.length`, `Furst` is opened in every file, and the compiler supplies it until the core module exists (user, 2026-12-11)
- [x] 2. Element access is `Slice.itemOr fallback i s`: element `i`, or `fallback` when `i` is out of range (negative included). No panic: errors come first, and an index taken from data is an expected failure, not a bug. `i` is `i64` like `Slice.length`. `Slice.item i s : Option<T>` can follow with Epic 9; `s[i]` is decided with array literals (15.1). ADR-0007.3p (user, 2026-12-11)
