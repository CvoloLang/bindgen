#include "native.h"

static int bias = 7;

int shared_add(int value)
{
    return value + bias;
}

void shared_set_bias(int value)
{
    bias = value;
}

int shared_apply(shared_transform transform, int value)
{
    return transform(value) + bias;
}

long long shared_add_wide(long long value, int* increment)
{
    long long result = value + *increment;
    *increment += bias;
    return result;
}
