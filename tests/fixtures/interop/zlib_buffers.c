/* Test buffer allocation only. Keep the SDK's own malloc/free symbols
 * separate from test imports; do not wrap any zlib API here. */
#include <stddef.h>
#include <stdlib.h>

void *fixture_zlib_allocate(size_t count)
{
    return malloc(count);
}

void fixture_zlib_release(void *buffer)
{
    free(buffer);
}
