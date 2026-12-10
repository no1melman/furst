# Step 6: `furst_rt_open/read/write/close` (roadmap step 6, ADR-0003.1p §3)

One topic at a time. Decided items move to the bottom with the answer. Written up as ADR-0011.4p (2026-12-10).

Fixed already: the wrappers are C in `runtime/`, plain libc calls for now, and later park the green thread on `EAGAIN` (ADR-0003.1p). Signatures use only types allowed by ADR-0011 §2.

## Decided

- [x] 1. A failure is returned as `-errno`; no separate way to read `errno`. Raw codes stay inside the core library: its public functions report errors as sum types, so a caller always knows why something failed (user, 2026-12-10). The code-to-case mapping is written in Furst, with a last case that carries any unmapped code
- [x] 1a. Plain sum types (no type parameters) and `match` come before the File library; each function returns its own type (`type OpenResult = | Opened of i32 | OpenFailed of IoError`) until generics bring `Result<E, T>`. Agreed "for now" (2026-12-10)
- [x] 2. `EINTR`: the wrapper retries a limited number of times, then returns `-EINTR`, which the library reports as its own case (`Interrupted`). The limit is one constant in the runtime, 10. `close` is never retried: Linux has already released the descriptor, so `EINTR` from it counts as success (2026-12-10)
- [x] 3. `read`/`write` return the count as libc does; no loop in the wrapper. A `write` that stops early is not an error: the library returns `WriteBlocked of Remaining: i64` (user's design), next to `Written` and a failure case carrying the `IoError`. `-EAGAIN` (11) is also `WriteBlocked`, with everything remaining. A truly full disk shows as `WriteBlocked` first if some bytes fitted, then `ENOSPC` on the next call (2026-12-10)
- [x] 4. `furst_rt.h` defines the flag and error numbers. They equal Linux's x86_64 values, so Linux passes them straight through; flags that differ on aarch64 are translated there. `open` always sets `O_CLOEXEC` (2026-12-10)
- [x] 4a. Windows is post-MVP, but low-level code is built so that each target can have its own implementation (user, 2026-12-10). The switch is in the C runtime: same functions, one implementation per OS, and nothing OS-specific in `furst_rt.h`. This changes ADR-0011 §6, which puts the switch in "a second implementation of the BCL's OS layer"; `furst.yaml` has no per-target `sources`, so switching there would need a new build feature
- [x] 5. `open` takes the path as pointer + length. The wrapper copies it, adds the NUL, rejects a path containing a NUL (`EINVAL`) and one over the OS limit (`ENAMETOOLONG`). The user wants this explained in the library's documentation, see the docs site item in `tasks.md` (2026-12-10)
- [x] 6. `SIGPIPE` is ignored before the entry point runs, so writing to a closed pipe or socket returns `-EPIPE` (2026-12-10)
- [x] 7. `open` rejects flags that `furst_rt.h` doesn't define with `EINVAL` (2026-12-10)
