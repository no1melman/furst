#include "furst_rt.h"

// Furst `main` takes `args : unit`, which has no runtime value; arguments are read through
// furst_argc/furst_argv.
int32_t furst_main(void);

int main(int argc, char** argv) {
    furst_init_args(argc, argv);
    furst_init_io();
    return furst_main();
}
