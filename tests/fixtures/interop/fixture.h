#ifndef BINDGEN_INTEROP_FIXTURE_H
#define BINDGEN_INTEROP_FIXTURE_H

typedef int (*fixture_transform)(int value);

int fixture_add(int left, int right);
int fixture_apply(fixture_transform transform, int value);

#endif
