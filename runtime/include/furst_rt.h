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

/// Error numbers, returned negated by the `furst_rt_*` I/O functions. The same on every target;
/// each target translates its own errors to these. An error without a name here still comes
/// back negated, with the target's own number.
enum {
    FURST_RT_EPERM = 1,
    FURST_RT_ENOENT = 2,
    FURST_RT_EINTR = 4,
    FURST_RT_EIO = 5,
    FURST_RT_ENXIO = 6,
    FURST_RT_EBADF = 9,
    FURST_RT_EAGAIN = 11,
    FURST_RT_ENOMEM = 12,
    FURST_RT_EACCES = 13,
    FURST_RT_EFAULT = 14,
    FURST_RT_EBUSY = 16,
    FURST_RT_EEXIST = 17,
    FURST_RT_ENODEV = 19,
    FURST_RT_ENOTDIR = 20,
    FURST_RT_EISDIR = 21,
    FURST_RT_EINVAL = 22,
    FURST_RT_ENFILE = 23,
    FURST_RT_EMFILE = 24,
    FURST_RT_ETXTBSY = 26,
    FURST_RT_EFBIG = 27,
    FURST_RT_ENOSPC = 28,
    FURST_RT_EROFS = 30,
    FURST_RT_EPIPE = 32,
    FURST_RT_ENAMETOOLONG = 36,
    FURST_RT_ELOOP = 40,
    FURST_RT_EOVERFLOW = 75,
    FURST_RT_ECONNRESET = 104,
    FURST_RT_EDQUOT = 122,
};

/// Flags for `furst_rt_open`. The same on every target.
enum {
    FURST_RT_O_RDONLY = 0,
    FURST_RT_O_WRONLY = 1,
    FURST_RT_O_RDWR = 2,
    FURST_RT_O_CREAT = 64,
    FURST_RT_O_EXCL = 128,
    FURST_RT_O_TRUNC = 512,
    FURST_RT_O_APPEND = 1024,
};

/// Makes writing to a closed pipe or socket return `-FURST_RT_EPIPE` instead of ending the
/// process. Called by the runtime's `main` before the Furst entry point.
void furst_init_io(void);

/// Opens a file and returns its descriptor. `path` is `length` bytes of UTF-8 without a NUL.
/// `mode` is the permissions of a file created by `FURST_RT_O_CREAT`. Programs started by this
/// one don't inherit the descriptor.
int32_t furst_rt_open(const uint8_t* path, uint64_t length, int32_t flags, int32_t mode);

/// Reads up to `count` bytes and returns how many were read; 0 is the end of the file.
int64_t furst_rt_read(int32_t fd, uint8_t* buffer, uint64_t count);

/// Writes up to `count` bytes and returns how many were written, which can be fewer.
int64_t furst_rt_write(int32_t fd, const uint8_t* buffer, uint64_t count);

/// Closes the descriptor. Never call it twice for one descriptor, even after an error.
int32_t furst_rt_close(int32_t fd);

#ifdef __cplusplus
}
#endif

#endif
