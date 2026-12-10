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

struct buffer_context
{
    int offset;
};

static buffer_context context = { 2 };

buffer_context *probe_create_context(void)
{
    return &context;
}

int probe_transform(buffer_context *token, int capacity, const unsigned char *source, unsigned char *data, int length, int *written, int status)
{
    if (token != &context || capacity < length || length < 0 ||
        (capacity == 0 && data != NULL) || (length == 0 && source != NULL))
        return -9;

    if (status != 0)
        return status;

    for (int index = 0; index < length; index++)
        data[index] = (unsigned char)(source[index] + token->offset);

    *written = length;
    return 0;
}

static int read_calls;

int probe_read(buffer_context *token, int length, int value, const unsigned char *data)
{
    read_calls++;
    if (token != &context || length < 0 || length > 4 ||
        (length == 0 && data != NULL) || (length > 0 && data == NULL))
        return -9;

    if (value < 0)
        return value;

    return token->offset + value + (length > 0 ? data[0] : 0);
}

int probe_read_calls(void)
{
    return read_calls;
}
