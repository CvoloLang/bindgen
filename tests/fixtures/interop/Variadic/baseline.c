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

    signed char negative = -123;
    unsigned short wide = 60000;
    if (!probe_check(6, negative) || !probe_check(6, (int)negative))
        return 8;
    if (!probe_check(7, real) || !probe_check(7, (double)real))
        return 9;
    if (!probe_check(8, wide) || !probe_check(8, (int)wide))
        return 10;
    if (!probe_check(9, narrow) || !probe_check(9, (int)narrow))
        return 11;

    return 0;
}
