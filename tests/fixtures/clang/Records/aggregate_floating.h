/**
 * Feature: distinguish INTEGER, SSE and MEMORY classes for naturally
 * aligned native aggregates with ordinary floating-point fields.
 */
typedef float real_word;

struct pure_float
{
    real_word value;
};

struct pure_double
{
    double value;
};

struct pure_array
{
    float values[2];
};

struct nested_pure
{
    struct pure_float value;
};

struct mixed
{
    real_word value;
    int count;
};

struct nested_mixed
{
    struct pure_float value;
    int count;
};

struct large_float
{
    float a;
    float b;
    float c;
    float d;
    float e;
};

struct large_double
{
    double a;
    double b;
    double c;
};

struct large_array
{
    double values[3];
};

struct split
{
    double value;
    int count;
};

struct pure_split
{
    double a;
    double b;
};

struct __attribute__((packed)) packed
{
    float value;
    int count;
};

struct pure_float bump_pure_float(struct pure_float value);
struct pure_double bump_pure_double(struct pure_double value);
struct pure_array bump_pure_array(struct pure_array value);
struct nested_pure bump_nested_pure(struct nested_pure value);
struct mixed bump_mixed(struct mixed value);
struct nested_mixed bump_nested_mixed(struct nested_mixed value);
struct large_float bump_large_float(struct large_float value);
struct large_double bump_large_double(struct large_double value);
struct large_array bump_large_array(struct large_array value);
struct split bump_split(struct split value);
struct pure_split bump_pure_split(struct pure_split value);
struct packed bump_packed(struct packed value);
extern struct mixed mixed_global;
