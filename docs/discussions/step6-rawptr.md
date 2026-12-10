# Step 6: `RawPtr<T>` and its intrinsics (EPICS 12.3, 12.8)

One topic at a time. Decided items move to the bottom with the answer. Written up as ADR-0011.3p (2026-12-10).

## Open

- [ ] 5. `read`/`write` assume the address is aligned for `T`, as in C. A `RawPtr<u8>` cast to `RawPtr<i32>` at an odd offset is undefined behaviour. Options: leave it, or add unaligned versions

## Decided
- [x] 1. The type name `RawPtr<T>` is usable anywhere, without `open` or `unsafe: true`. Only the operations in `Furst.Unsafe.RawPtr` are gated. Agreed "for now" (2026-12-10)
- [x] 2. `offset` takes `i64`: steps backwards, matches what C's `read`/`write` return, no conversion to LLVM. Literals need `1L` until 7.18. Agreed "for now" (2026-12-10)
- [x] 3. Compile error when nothing fixes a `RawPtr`'s pointee type (no silent `i32`), and for `RawPtr<unit>` (no size). C's `void*` is `RawPtr<u8>` plus `RawPtr.cast`. The unknown-type rule can relax to "becomes generic" with EPICS 8.3. Agreed 2026-12-10
- [x] 4. `RawPtr<struct>` in an `extern` is a compile error until `[<Align(Preserve)>]` exists (12.7): the compiler may reorder fields. Fine inside Furst code. Agreed 2026-12-10
