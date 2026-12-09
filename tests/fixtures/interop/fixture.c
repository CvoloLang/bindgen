#include "fixture.h"

int fixture_add(int left, int right)
{
    return left + right;
}

int fixture_apply(fixture_transform transform, int value)
{
    return transform(value);
}
