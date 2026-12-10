/**
 * Feature: verify named nested record storage recursively before classifying
 * native by-value calls. Embedded size is not a separate transport class.
 */
struct inner_word
{
    int value;
};

typedef struct inner_word inner_alias;

struct inner_twelve
{
    int a;
    int b;
    int c;
};

struct nested_small
{
    inner_alias first;
    inner_alias second;
};

struct nested_large
{
    struct inner_twelve inner;
    long long total;
};

struct nested_deep
{
    struct nested_large value;
};

struct inner_pointer
{
    int* data;
};

struct nested_pointer
{
    struct inner_pointer value;
};

struct nested_split
{
    struct inner_twelve inner;
};

struct inner_float
{
    float value;
};

struct nested_float
{
    struct inner_float inner;
};

struct __attribute__((packed)) inner_packed
{
    unsigned char tag;
    int value;
};

struct nested_packed
{
    struct inner_packed inner;
};

union inner_union
{
    int value;
    unsigned int other;
};

struct nested_union
{
    union inner_union inner;
};

struct nested_array
{
    struct inner_word values[2];
};

struct nested_small bump_nested_small(struct nested_small value);
struct nested_large bump_nested_large(struct nested_large value);
struct nested_deep bump_nested_deep(struct nested_deep value);
struct nested_pointer bump_nested_pointer(struct nested_pointer value);
struct inner_twelve bump_inner_twelve(struct inner_twelve value);
struct nested_split bump_nested_split(struct nested_split value);
struct nested_float bump_nested_float(struct nested_float value);
struct nested_packed bump_nested_packed(struct nested_packed value);
struct nested_union bump_nested_union(struct nested_union value);
struct nested_array bump_nested_array(struct nested_array value);
extern struct nested_small nested_global;
