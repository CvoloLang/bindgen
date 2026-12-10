/**
 * Feature: verify overlapping natural C union storage and its transport
 * class without changing raw union identity or inventing a tagged layout.
 */
union number
{
    long long integer;
    double real;
};

typedef union number number_alias;

struct large_payload
{
    long long a;
    long long b;
    long long c;
};

union large
{
    struct large_payload payload;
    int integer;
};

struct nested
{
    union number payload;
};

union sse
{
    double real;
    float small;
};

union split
{
    int values[3];
};

union __attribute__((packed)) packed_value
{
    int integer;
    double real;
};

union __attribute__((aligned(16))) aligned_value
{
    int integer;
    double real;
};

union bits
{
    unsigned int value : 3;
    int integer;
};

union number bump_number(union number value);
union large bump_large(union large value);
typedef union large large_alias;
large_alias bump_large_alias(large_alias value);
void bump_large_in_place(union large* value);
struct nested bump_nested(struct nested value);
number_alias bump_alias(number_alias value);
union sse bump_sse(union sse value);
union split bump_split(union split value);
union packed_value bump_packed(union packed_value value);
union aligned_value bump_aligned(union aligned_value value);
union bits bump_bits(union bits value);
extern union number number_global;
