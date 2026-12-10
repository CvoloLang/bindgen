#include <stdlib.h>

static int created;
static int destroyed;
static unsigned char storage;
static int live;

void* probe_create(int available)
{
    if (!available)
        return NULL;

    if (live)
        abort();

    live = 1;
    created++;
    return &storage;
}

void probe_destroy(void* value)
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
