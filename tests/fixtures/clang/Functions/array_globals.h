/**
 * Feature: import fixed scalar arrays as inline foreign storage, not
 * pointer slots; preserve const and target-dependent scalar element types.
 * Incomplete, zero-sized, oversized and unresolved element storage is omitted.
 */
typedef const int fixed_values[3];
typedef unsigned long native_word;
extern int values[4];
extern int values[4];
extern const int readonly_values[3];
extern fixed_values aliased;
extern unsigned long words[2];
extern double ratios[2];
extern unsigned char bytes[8];
extern int completed[];
extern int completed[2];
extern int incomplete[];
extern int zero[0];
extern char oversized[268435456];
extern int matrix[2][3];
extern int* slots[2];
extern native_word unresolved[4];
extern volatile int volatile_values[3];
extern int (*row)[4];
static int hidden[2];
extern int hidden[2];
