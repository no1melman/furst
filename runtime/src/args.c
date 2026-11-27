#include "furst_rt.h"

#include <stddef.h>

static int stored_argc = 0;
static char** stored_argv = NULL;

void furst_init_args(int argc, char** argv) {
    stored_argc = argc;
    stored_argv = argv;
}

int64_t furst_argc(void) {
    return stored_argc;
}

const char* furst_argv(int64_t i) {
    if (i < 0 || i >= stored_argc) {
        return NULL;
    }
    return stored_argv[i];
}
