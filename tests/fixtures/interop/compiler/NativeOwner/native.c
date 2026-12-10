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
