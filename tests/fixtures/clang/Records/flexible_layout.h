/**
 * Feature: measure flexible array member storage without exposing an
 * incomplete array as a fixed Cvolo field. sizeof and offsetof may differ.
 */
struct bytes
{
    unsigned int count;
    unsigned char data[];
};

struct padded
{
    double value;
    unsigned char tag;
    unsigned char data[];
};

typedef long entries[];
typedef entries entry_alias;

struct numbers
{
    unsigned int count;
    entry_alias data;
};

struct __attribute__((packed)) packed
{
    unsigned char tag;
    int data[];
};

struct zero
{
    unsigned int count;
    unsigned char data[0];
};

struct fixed_array
{
    unsigned int count;
    unsigned char data[4];
};

void use_bytes(struct bytes* value);
void use_padded(struct padded* value);
void use_numbers(struct numbers* value);
void use_packed(struct packed* value);
void use_zero(struct zero* value);
void use_fixed(struct fixed_array* value);
