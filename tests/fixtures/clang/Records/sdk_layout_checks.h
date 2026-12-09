/**
 * Feature: compiler layout verification uses final emitted qualified names,
 * checks physical offsets and omits unsupported native records.
 */
struct sdk_record
{
    unsigned char tag;
    int value;
};

struct sdkRecord
{
    long long value;
};

struct mixed_fields
{
    unsigned char tag;
    int packed_value __attribute__((packed));
    int value;
};

struct unsupported
{
    unsigned flag : 1;
};

void use_record(struct sdk_record* value);
void use_mixed(struct mixed_fields* value);
void use_unsupported(struct unsupported* value);
