#include "native.h"

static int double_value(int value)
{
    return value * 2;
}

int main(void)
{
    if (shared_add(35) != 42)
        return 1;

    shared_set_bias(2);
    if (shared_apply(double_value, 20) != 42 || shared_add(40) != 42)
        return 2;

    int value = 40;
    if (shared_add_wide(4294967297LL, &value) != 4294967337LL || value != 42)
        return 3;

    return 0;
}
