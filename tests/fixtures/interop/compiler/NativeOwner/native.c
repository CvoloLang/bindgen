#include <stdlib.h>
#include "native.h"

struct probe_owner
{
    unsigned char value;
};

static int created;
static int destroyed;
static probe_owner storage;
static int live;

probe_owner* probe_create(int available)
{
    if (!available)
        return NULL;

    if (live)
        abort();

    live = 1;
    created++;
    return &storage;
}

void probe_destroy(probe_owner* value)
{
    if (value != &storage || !live)
        abort();

    live = 0;
    destroyed++;
}

int probe_created(void)
{
    return created;
}

int probe_destroyed(void)
{
    return destroyed;
}

int probe_text(const char* value)
{
    if (!value)
        return -1;

    const unsigned char* bytes = (const unsigned char*)value;
    if (bytes[0] == 0)
        return 0;

    if (bytes[0] == 0x41 && bytes[1] == 0xC3 && bytes[2] == 0xA9 && bytes[3] == 0)
        return 3;

    return -2;
}
