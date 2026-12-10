#include <stddef.h>

/* A synchronous read-only byte buffer, with explicit null-for-empty policy. */
int probe_bytes(const unsigned char* data, int length)
{
    if (length == 0)
        return data == NULL ? 0 : -1;

    if (length != 4 || data == NULL)
        return -2;

    if (data[0] != 65 || data[1] != 0 || data[2] != 255)
        return -3;

    if (data[3] == 66)
        return 4;

    if (data[3] == 67)
        return 5;

    return -4;
}
