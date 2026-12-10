/**
 * Feature: verify one-dimensional fixed array storage inside native by-value
 * records, including typedef extents and nested integer-class elements.
 */
struct array_element
{
    int a;
    int b;
};

typedef int word_array[2];

struct array_small
{
    int values[2];
};

struct array_large
{
    struct array_element values[3];
};

struct array_alias
{
    word_array values;
};

struct array_split
{
    int values[3];
};

struct array_float
{
    float values[2];
};

struct array_flexible
{
    int count;
    int values[];
};

struct array_zero
{
    int count;
    int values[0];
};

struct array_matrix
{
    int values[2][3];
};

struct array_pointers
{
    int* values[3];
};

struct array_small bump_array_small(struct array_small value);
struct array_large bump_array_large(struct array_large value);
struct array_alias bump_array_alias(struct array_alias value);
struct array_split bump_array_split(struct array_split value);
struct array_float bump_array_float(struct array_float value);
struct array_flexible bump_array_flexible(struct array_flexible value);
struct array_zero bump_array_zero(struct array_zero value);
struct array_matrix bump_array_matrix(struct array_matrix value);
struct array_pointers bump_array_pointers(struct array_pointers value);
extern struct array_small array_global;
