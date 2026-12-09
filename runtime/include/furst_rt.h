#ifndef FURST_RT_H
#define FURST_RT_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/// Prints `panic: <msg>` and `  at <file>:<line>:<col>` to stderr, then exits with code 101.
__attribute__((noreturn)) void furst_panic(const char* msg, const char* file, int64_t line,
                                           int64_t col);

/// Allocates a heap block of `size` data bytes with refcount 1. Returns a pointer to the data,
/// which follows the `[refcount | alloc_id]` header. Panics when out of memory.
void* furst_alloc(uint64_t size);

/// Increments the refcount of a block returned by `furst_alloc`. NULL is ignored.
void furst_retain(void* data);

/// Decrements the refcount; at zero calls `drop(data)` (if not NULL) and frees the block.
/// NULL is ignored.
void furst_release(void* data, void (*drop)(void*));

/// Stores the process arguments. Called by the runtime's `main` before the Furst entry point.
void furst_init_args(int argc, char** argv);

/// Number of process arguments, including the program name.
int64_t furst_argc(void);

/// Process argument `i`, or NULL when `i` is out of range.
const char* furst_argv(int64_t i);

#ifdef __cplusplus
}
#endif

#endif
