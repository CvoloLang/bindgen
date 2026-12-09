/**
 * Feature: record-level packing and alignment cannot be ignored by the
 * generated ABI. Until Cvolo implements these layouts, modified records
 * and records embedding them remain opaque (CVLX2005).
 * Native attributes and declared fields are retained in the source model.
 */
struct ordinary
{
    char tag;
    int value;
};

struct __attribute__((packed)) packed_record
{
    char tag;
    int value;
};

struct __attribute__((aligned(16))) aligned_record
{
    int value;
};

struct __attribute__((packed, aligned(8))) packed_aligned_record
{
    char tag;
    int value;
};

union __attribute__((packed)) packed_union
{
    char tag;
    int value;
};

union __attribute__((aligned(16))) aligned_union
{
    int value;
    float real;
};

#pragma pack(push, 2)
struct pragma_record
{
    char tag;
    int value;
};
#pragma pack(pop)

struct embedding
{
    struct packed_record record;
};

struct array_embedding
{
    union aligned_union values[2];
};

struct references
{
    struct packed_record* record;
    union aligned_union* value;
};

void use_ordinary(struct ordinary* value);
void use_packed(struct packed_record* value);
void use_aligned(struct aligned_record* value);
void use_packed_aligned(struct packed_aligned_record* value);
void use_packed_union(union packed_union* value);
void use_aligned_union(union aligned_union* value);
void use_pragma(struct pragma_record* value);
void use_embedding(struct embedding* value);
void use_array_embedding(struct array_embedding* value);
void use_references(struct references* value);

struct packed_record get_packed(void);
union aligned_union get_aligned_union(void);
