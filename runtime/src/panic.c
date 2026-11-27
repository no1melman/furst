#include "furst_rt.h"

#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>

void furst_panic(const char* msg, const char* file, int64_t line, int64_t col) {
    fprintf(stderr, "panic: %s\n  at %s:%" PRId64 ":%" PRId64 "\n", msg, file, line, col);
    exit(101);
}
