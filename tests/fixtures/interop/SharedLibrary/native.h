/**
 * Feature: generated shared-library bindings retain scalar calls and
 * native callback identity across a deployed dynamic library.
 */
#ifndef BINDGEN_SHARED_FIXTURE_H
#define BINDGEN_SHARED_FIXTURE_H

typedef int (*shared_transform)(int value);

int shared_add(int value);
void shared_set_bias(int bias);
int shared_apply(shared_transform transform, int value);
long long shared_add_wide(long long value, int* increment);

#endif
