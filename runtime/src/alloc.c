#include "furst_rt.h"

#include <stdlib.h>

typedef struct {
    uint64_t refcount;
    uint64_t alloc_id;
} furst_header;

enum { FURST_DEFAULT_ALLOC_ID = 0 };

static furst_header* header_of(void* data) {
    return (furst_header*)((char*)data - sizeof(furst_header));
}

void* furst_alloc(uint64_t size) {
    if (size > SIZE_MAX - sizeof(furst_header)) {
        furst_panic("out of memory", __FILE__, __LINE__, 0);
    }
    furst_header* header = malloc(sizeof(furst_header) + (size_t)size);
    if (header == NULL) {
        furst_panic("out of memory", __FILE__, __LINE__, 0);
    }
    header->refcount = 1;
    header->alloc_id = FURST_DEFAULT_ALLOC_ID;
    return header + 1;
}

void furst_retain(void* data) {
    if (data == NULL) {
        return;
    }
    header_of(data)->refcount++;
}

void furst_release(void* data, void (*drop)(void*)) {
    if (data == NULL) {
        return;
    }
    furst_header* header = header_of(data);
    if (--header->refcount != 0) {
        return;
    }
    if (drop != NULL) {
        drop(data);
    }
    free(header);
}
