/**
 * Feature: const qualifiers belong to the immediate pointee of each C pointer
 * layer, including parenthesized pointers to fixed arrays.
 * Top-level pointer const, volatile and restrict are not represented in the
 * current binding model.
 */
struct qualified_pointers
{
    const int* read_only;
    int* const fixed_address;
    int* const* read_only_address;
    const int* const* both_read_only;
    const int** mutable_address;
    int* volatile* volatile_address;
    int* const* const* three_layers;
    const int (*read_only_row)[4];
    int (*const* row_address)[4];
    int (*const fixed_row)[4];
    int* const (*read_only_pointer_row)[4];
    const int* (*mutable_pointer_row)[4];
};

void use_qualified_pointers(struct qualified_pointers* value);
void consume_qualified(const int* const* value);
void consume_restricted(int* restrict value);
