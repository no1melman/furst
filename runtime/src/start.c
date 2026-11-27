#include "furst_rt.h"

// Furst `main` takes 0 or 1 i32 params; the C ABI ignores the extra arg in the 0-param case.
int32_t furst_main(int32_t argc);

int main(int argc, char** argv) {
    furst_init_args(argc, argv);
    return furst_main(argc);
}
