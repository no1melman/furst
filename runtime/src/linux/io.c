#define _POSIX_C_SOURCE 200809L

#include "furst_rt.h"

#include <errno.h>
#include <fcntl.h>
#include <limits.h>
#include <signal.h>
#include <stdbool.h>
#include <string.h>
#include <unistd.h>

#define SAME_AS_LINUX(name) _Static_assert(FURST_RT_##name == name, #name " needs translating")

SAME_AS_LINUX(EPERM);
SAME_AS_LINUX(ENOENT);
SAME_AS_LINUX(EINTR);
SAME_AS_LINUX(EIO);
SAME_AS_LINUX(ENXIO);
SAME_AS_LINUX(EBADF);
SAME_AS_LINUX(EAGAIN);
SAME_AS_LINUX(ENOMEM);
SAME_AS_LINUX(EACCES);
SAME_AS_LINUX(EFAULT);
SAME_AS_LINUX(EBUSY);
SAME_AS_LINUX(EEXIST);
SAME_AS_LINUX(ENODEV);
SAME_AS_LINUX(ENOTDIR);
SAME_AS_LINUX(EISDIR);
SAME_AS_LINUX(EINVAL);
SAME_AS_LINUX(ENFILE);
SAME_AS_LINUX(EMFILE);
SAME_AS_LINUX(ETXTBSY);
SAME_AS_LINUX(EFBIG);
SAME_AS_LINUX(ENOSPC);
SAME_AS_LINUX(EROFS);
SAME_AS_LINUX(EPIPE);
SAME_AS_LINUX(ENAMETOOLONG);
SAME_AS_LINUX(ELOOP);
SAME_AS_LINUX(EOVERFLOW);
SAME_AS_LINUX(ECONNRESET);
SAME_AS_LINUX(EDQUOT);

SAME_AS_LINUX(O_RDONLY);
SAME_AS_LINUX(O_WRONLY);
SAME_AS_LINUX(O_RDWR);
SAME_AS_LINUX(O_CREAT);
SAME_AS_LINUX(O_EXCL);
SAME_AS_LINUX(O_TRUNC);
SAME_AS_LINUX(O_APPEND);

enum {
    INTERRUPT_RETRIES = 10,
    KNOWN_FLAGS = FURST_RT_O_WRONLY | FURST_RT_O_RDWR | FURST_RT_O_CREAT | FURST_RT_O_EXCL |
                  FURST_RT_O_TRUNC | FURST_RT_O_APPEND,
};

static bool retry_interrupted(int64_t result, int* retries) {
    return result < 0 && errno == EINTR && (*retries)++ < INTERRUPT_RETRIES;
}

static int64_t result_or_error(int64_t result) {
    return result < 0 ? -errno : result;
}

void furst_init_io(void) {
    signal(SIGPIPE, SIG_IGN);
}

int32_t furst_rt_open(const uint8_t* path, uint64_t length, int32_t flags, int32_t mode) {
    char name[PATH_MAX];
    if (length == 0) {
        return -FURST_RT_ENOENT;
    }
    if (length >= sizeof(name)) {
        return -FURST_RT_ENAMETOOLONG;
    }
    if ((flags & ~KNOWN_FLAGS) != 0 || memchr(path, '\0', length) != NULL) {
        return -FURST_RT_EINVAL;
    }
    memcpy(name, path, length);
    name[length] = '\0';

    int64_t result;
    int retries = 0;
    do {
        result = open(name, flags | O_CLOEXEC, (mode_t)mode);
    } while (retry_interrupted(result, &retries));
    return (int32_t)result_or_error(result);
}

int64_t furst_rt_read(int32_t fd, uint8_t* buffer, uint64_t count) {
    int64_t result;
    int retries = 0;
    do {
        result = read(fd, buffer, count);
    } while (retry_interrupted(result, &retries));
    return result_or_error(result);
}

int64_t furst_rt_write(int32_t fd, const uint8_t* buffer, uint64_t count) {
    int64_t result;
    int retries = 0;
    do {
        result = write(fd, buffer, count);
    } while (retry_interrupted(result, &retries));
    return result_or_error(result);
}

int32_t furst_rt_close(int32_t fd) {
    // Linux frees the descriptor even when interrupted, so a retry could close someone else's
    if (close(fd) < 0 && errno != EINTR) {
        return -errno;
    }
    return 0;
}
