#include "fixture.h"

const int fixture_version = 7;
int fixture_counter = 10;
int* fixture_pointer = &fixture_counter;
fixture_transform fixture_callback = 0;
int fixture_values[4] = { 10, 20, 30, 40 };
const int fixture_readonly_values[3] = { 2, 4, 8 };

int fixture_values_size(void)
{
    return (int)sizeof(fixture_values);
}

int fixture_read_value(int index)
{
    return fixture_values[index];
}

void fixture_bump_values(void)
{
    for (int i = 0; i < 4; i++)
    {
        fixture_values[i] += i + 1;
    }
}

struct fixture_state fixture_state_value = { 10, 20, 30 };
const struct fixture_state fixture_fixed_state = { 1, 2, 3 };

int fixture_state_size(void)
{
    return (int)sizeof(struct fixture_state);
}

int fixture_read_state(void)
{
    return fixture_state_value.a + fixture_state_value.b + fixture_state_value.c;
}

void fixture_bump_state(void)
{
    fixture_state_value.a += 1;
    fixture_state_value.b += 2;
    fixture_state_value.c += 3;
}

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

fixture_alias_pair fixture_bump_alias_pair(fixture_alias_pair value)
{
    value.a -= 3;
    value.b += 5;
    return value;
}

fixture_pointer_box fixture_replace_pointer(fixture_pointer_box value, int* replacement)
{
    if (value.data && *value.data == 37)
        value.data = replacement;
    else
        value.data = 0;

    return value;
}

fixture_pointer_large fixture_update_pointer_large(fixture_pointer_large value, int* replacement)
{
    if (value.data && *value.data == 37 && value.context == (void*)replacement)
    {
        value.data = replacement;
        value.count += *replacement;
    }
    else
    {
        value.data = 0;
        value.count = -1;
    }

    return value;
}

fixture_nested_small fixture_bump_nested_small(fixture_nested_small value)
{
    value.pair.a -= 2;
    value.pair.b += 3;
    return value;
}

fixture_nested_large fixture_bump_nested_large(fixture_nested_large value)
{
    value.inner.a += 1;
    value.inner.b += 2;
    value.inner.c += 3;
    value.total += 4294967297LL;
    return value;
}

fixture_array_small fixture_bump_array_small(fixture_array_small value)
{
    value.values[0] -= 3;
    value.values[1] += 5;
    return value;
}

fixture_array_large fixture_bump_array_large(fixture_array_large value)
{
    for (int i = 0; i < 3; i++)
    {
        value.values[i].a += i + 1;
        value.values[i].b -= i + 1;
    }

    return value;
}

fixture_enum_box fixture_update_enum_box(fixture_enum_box value)
{
    if (value.mode == fixture_mode_negative && value.code == fixture_state_code_initial)
    {
        value.mode = fixture_mode_positive;
        value.code = fixture_state_code_ready;
    }

    return value;
}

fixture_mixed_float fixture_bump_mixed_float(fixture_mixed_float value)
{
    value.value *= -2.0f;
    value.count += 5;
    return value;
}

fixture_large_double fixture_bump_large_double(fixture_large_double value)
{
    value.a += 0.5;
    value.b *= -2.0;
    value.c -= 1.25;
    return value;
}

fixture_callback_box fixture_replace_callback(fixture_callback_box value, fixture_transform replacement)
{
    if (value.callback && value.callback(40) == 42)
        value.callback = replacement;

    return value;
}

fixture_number fixture_bump_number(fixture_number value)
{
    value.integer += 5;
    return value;
}

fixture_large_union fixture_bump_large_union(fixture_large_union value)
{
    value.info.a += 1;
    value.info.g += 7;
    return value;
}
