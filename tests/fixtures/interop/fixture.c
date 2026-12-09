#include "fixture.h"

const int fixture_version = 7;
int fixture_counter = 10;
int* fixture_pointer = &fixture_counter;
fixture_transform fixture_callback = 0;

int fixture_read_pointer(void)
{
    return *fixture_pointer;
}

int fixture_call_stored(int value)
{
    return fixture_callback ? fixture_callback(value) : -1;
}

int fixture_read_counter(void)
{
    return fixture_counter;
}

void fixture_bump_counter(void)
{
    fixture_counter += 5;
}

int fixture_add(int left, int right)
{
    return left + right;
}

int fixture_apply(fixture_transform transform, int value)
{
    return transform(value);
}

fixture_pair fixture_bump_pair(fixture_pair value)
{
    value.a += 1;
    value.b += 2;
    return value;
}

fixture_info fixture_make_info(int start)
{
    fixture_info result = { start, start + 1, start + 2, start + 3, start + 4, start + 5, start + 6 };
    return result;
}

fixture_info fixture_bump_info(fixture_info value)
{
    value.a += 10;
    value.b += 20;
    value.c += 30;
    value.d += 40;
    value.e += 50;
    value.f += 60;
    value.g += 70;
    return value;
}
