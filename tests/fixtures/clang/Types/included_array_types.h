/**
 * Feature: external array typedefs retain inline storage, nested pointer
 * targets and Clang's parameter decay. Incomplete and zero extents remain
 * opaque in storage positions rather than turning into pointer fields.
 */
#include "included_array_dependency.h"

struct array_holder
{
    words_alias words;
    included_grid grid;
    included_slots slots;
    included_rows rows;
};

void use_holder(struct array_holder* value);
void consume_words(words_alias value);
void consume_grid(included_grid value);
void consume_readonly(included_readonly value);
void consume_row(included_row value);
void consume_fixed_row(included_fixed_row value);
typedef included_words local_words;
void consume_local(local_words* value);

struct flexible_holder
{
    int tag;
    included_tail bytes;
};
struct zero_holder
{
    int tag;
    included_zero bytes;
};
void use_flexible(struct flexible_holder* value);
void use_zero(struct zero_holder* value);
void use_tail(included_tail* value);
void use_zero_array(included_zero* value);
struct flexible_holder get_flexible(void);
struct zero_holder get_zero(void);
void unsupported_aligned(included_aligned_array* value);
