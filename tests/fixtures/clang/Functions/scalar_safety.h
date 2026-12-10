/**
 * Feature: scalar-only native forwarding functions require explicit unsafe
 * context, including calls with no arguments or no return value.
 */
int scalar_add(int left, int right);
void scalar_reset(void);
int scalar_get(void);
