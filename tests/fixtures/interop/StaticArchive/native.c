#include "native.h"

int archive_support_add(int value);

int archive_add(int value)
{
    return archive_support_add(value);
}

int archive_apply(archive_transform transform, int value)
{
    return archive_support_add(transform(value));
}
