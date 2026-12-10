/**
 * Feature: included callback arrays use named delegate elements or lower
 * anonymous callback elements, without losing inline extents.
 */
#include "included_callback_array_dependency.h"

struct callback_storage
{
    external_entries entries;
    external_matrix matrix;
    external_slots slots;
    external_inline_entries inline_entries;
};
void use_storage(struct callback_storage* value);
void consume_entries(external_entries value);
void consume_matrix(external_matrix value);
void consume_table(external_table value);
void consume_inline_table(external_inline_table value);

struct bad_storage { bad_entries entries; };
struct bad_inline_storage { bad_inline_entries entries; };
struct legacy_storage { legacy_entries entries; };
void use_bad(struct bad_storage* value);
void use_bad_inline(struct bad_inline_storage* value);
void use_legacy(struct legacy_storage* value);
int independent(int value);
