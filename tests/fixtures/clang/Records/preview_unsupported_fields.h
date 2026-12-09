/**
 * Feature: unsupported field-specific layout, flexible arrays and bitfields
 * remain opaque even in the INC 11.9 source preview.
 */
struct field_packed
{
    char tag;
    int value __attribute__((packed));
};

struct field_aligned
{
    char tag;
    int value __attribute__((aligned(16)));
};

struct flexible
{
    int count;
    char bytes[];
};

struct bit_fields
{
    unsigned flags : 3;
    int value;
};

void use_field_packed(struct field_packed* value);
void use_field_aligned(struct field_aligned* value);
void use_flexible(struct flexible* value);
void use_bit_fields(struct bit_fields* value);
