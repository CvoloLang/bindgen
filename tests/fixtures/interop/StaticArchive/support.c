#include "native.h"

int archive_counter = 7;

int archive_support_add(int value)
{
    return value + archive_counter;
}
