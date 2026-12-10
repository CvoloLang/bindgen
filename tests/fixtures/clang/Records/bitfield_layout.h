/**
 * Feature: Clang measures physical bit positions for opaque native records,
 * including unnamed fields, alignment barriers, unions and target packing.
 */
struct bit_record
{
    unsigned int low : 3;
    unsigned int : 2;
    signed int high : 5;
    unsigned int : 0;
    unsigned int tail : 4;
    unsigned char tag;
};

union bit_union
{
    unsigned int first : 3;
    signed int second : 7;
    unsigned int whole;
};

struct __attribute__((packed)) bit_packed
{
    unsigned int low : 3;
    unsigned int high : 6;
    unsigned char tag;
};

void use_record(struct bit_record* value);
void use_union(union bit_union* value);
void use_packed(struct bit_packed* value);
