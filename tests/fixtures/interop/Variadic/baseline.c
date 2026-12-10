#include "native.h"

int main(void)
{
    const int value = 42;
    unsigned char narrow = 250;
    float real = 3.5f;

    if (!probe_check(0))
        return 1;
    if (!probe_check(1, -42))
        return 2;
    if (!probe_check(2, &value))
        return 3;
    if (!probe_check(3, 2.5))
        return 4;
    if (!probe_check(4, 17, 1.25, &value, 4294967297L, -0.5))
        return 5;
    if (!probe_check(5, (int)narrow, (double)real))
        return 6;
    if (!probe_check(5, narrow, real))
        return 7;

    return 0;
}
