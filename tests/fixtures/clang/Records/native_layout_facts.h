/**
 * Feature: native record layout facts are measured by Clang for the requested
 * target, independently of Cvolo storage compatibility and call transport.
 */
struct ordinary
{
    unsigned char tag;
    int value;
};

struct __attribute__((packed)) packed_record
{
    unsigned char tag;
    int value;
};

#pragma pack(push, 2)
struct pragma_record
{
    unsigned char tag;
    int value;
};
union pragma_union
{
    unsigned char tag;
    int value;
};
#pragma pack(pop)

#pragma pack(push, 4)
struct pragma_four
{
    unsigned char tag;
    long long value;
};
#pragma pack(pop)

struct __attribute__((packed, aligned(8))) packed_aligned_record
{
    unsigned char tag;
    int value;
};

union __attribute__((aligned(16))) aligned_union
{
    int value;
    float real;
};

struct __attribute__((packed)) outer
{
    unsigned char tag;
    union aligned_union value;
};

typedef struct
{
    unsigned char tag;
    long long value;
} native_pair;

struct record_array
{
    native_pair values[2];
};

struct flexible
{
    int length;
    unsigned char data[];
};

struct bit_fields
{
    unsigned flags : 3;
};

struct incomplete;

void use_ordinary(struct ordinary* value);
void use_packed(struct packed_record* value);
void use_pragma(struct pragma_record* value);
void use_pragma_four(struct pragma_four* value);
void use_pragma_union(union pragma_union* value);
void use_packed_aligned(struct packed_aligned_record* value);
void use_outer(struct outer* value);
void use_array(struct record_array* value);
void use_flexible(struct flexible* value);
void use_bits(struct bit_fields* value);
void use_incomplete(struct incomplete* value);
