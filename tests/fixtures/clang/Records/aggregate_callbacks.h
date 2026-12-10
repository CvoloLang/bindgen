/**
 * Feature: native callback fields retain a fixed C prototype and native
 * delegate identity when their containing records cross the ABI by value.
 */
typedef int (*transform)(int);
typedef transform transform_alias;
typedef int (*pointer_callback)(const int*, void*);
typedef int (*variadic_callback)(int, ...);
typedef int (*legacy_callback)();

struct payload
{
    int value;
};

typedef struct payload (*aggregate_callback)(struct payload);

struct callback_box
{
    transform callback;
};

struct inline_box
{
    int (*callback)(int);
};

struct alias_box
{
    transform_alias callback;
};

struct array_box
{
    transform callbacks[3];
};

struct large_box
{
    transform callback;
    long long first;
    long long second;
};

struct pointer_box
{
    pointer_callback callback;
};

struct split_box
{
    transform callback;
    int count;
};

struct variadic_box
{
    variadic_callback callback;
};

struct legacy_box
{
    legacy_callback callback;
};

struct aggregate_box
{
    aggregate_callback callback;
};

struct __attribute__((packed)) packed_box
{
    unsigned char tag;
    transform callback;
};

struct callback_box use_callback(struct callback_box value);
struct inline_box use_inline(struct inline_box value);
struct alias_box use_callback_alias(struct alias_box value);
struct array_box use_callback_array(struct array_box value);
struct large_box use_callback_large(struct large_box value);
struct pointer_box use_pointer_callback(struct pointer_box value);
struct split_box use_callback_split(struct split_box value);
struct variadic_box use_variadic(struct variadic_box value);
struct legacy_box use_legacy(struct legacy_box value);
struct aggregate_box use_aggregate(struct aggregate_box value);
struct packed_box use_packed(struct packed_box value);
