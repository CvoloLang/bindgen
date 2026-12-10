#include "native.h"

static int double_value(int value)
{
    return value * 2;
}

int main(void)
{
    if (archive_counter != 7 || archive_add(35) != 42)
        return 1;

    archive_counter = 2;
    if (archive_apply(double_value, 20) != 42 || archive_add(40) != 42)
        return 2;

    return 0;
}
