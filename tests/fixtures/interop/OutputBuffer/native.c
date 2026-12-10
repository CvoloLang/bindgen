#include "native.h"
#include <stddef.h>

static unsigned char storage[4];

unsigned char *probe_storage(void)
{
    return storage;
}

int probe_fill(unsigned char *data, int capacity, int *written)
{
    if (capacity == 0)
    {
        *written = 0;
        return data == NULL ? 0 : -2;
    }

    if (data == NULL || capacity < 0)
        return -3;

    data[0] = 42;
    switch (capacity)
    {
        case 1:
            *written = 1;
            return 0;
        case 2:
            *written = 1;
            return -7;
        case 3:
            *written = 4;
            return 0;
        case 4:
            return 0;
        default:
            return -8;
    }
}
