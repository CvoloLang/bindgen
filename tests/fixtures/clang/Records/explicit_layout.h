/**
 * Feature: field-specific native placement is expressed using measured
 * sequential or explicit layout in the INC 11.9 preview, not new field
 * packing attributes. The normal alpha fallback remains opaque.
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

struct mixed_fields
{
    unsigned char tag;
    int packed_value __attribute__((packed));
    int value;
};

struct embedding
{
    struct mixed_fields items[2];
};

void use_field_packed(struct field_packed* value);
void use_field_aligned(struct field_aligned* value);
void use_mixed(struct mixed_fields* value);
void use_embedding(struct embedding* value);
struct mixed_fields get_mixed(void);
