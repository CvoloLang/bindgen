/**
 * Feature: retain named and unnamed bitfields, zero-width barriers and
 * evaluated bit widths in declaration order; never emit bitfield storage
 * as ordinary Cvolo fields. Pointer-only uses remain available.
 */
enum widths
{
    FIRST_WIDTH = 3
};

struct bits
{
    unsigned first : FIRST_WIDTH;
    unsigned : 5;
    unsigned : 0;
    signed int second : 7;
    _Bool active : 1;
    unsigned bitfield_1;
};

union variants
{
    unsigned word : 9;
    unsigned : 2;
    int whole;
};

struct only_unnamed
{
    unsigned : 3;
    unsigned : 0;
};

struct embedded
{
    struct bits child;
};

struct ordinary
{
    unsigned value;
};

void use_bits(struct bits* value);
void use_variants(union variants* value);
void use_only_unnamed(struct only_unnamed* value);
void use_embedded(struct embedded* value);
void use_ordinary(struct ordinary* value);
struct bits get_bits(void);
union variants get_variants(void);
struct only_unnamed get_only_unnamed(void);
