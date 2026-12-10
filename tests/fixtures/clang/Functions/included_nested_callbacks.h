/**
 * Feature: referenced nested external callable signatures preserve
 * their native identity and are validated through the shared ABI rules.
 */
#include "included_nested_callback_dependency.h"
void use_named(named_factory value);
void use_inline(inline_consumer value);
void use_factory(inline_factory value);
void use_slots(nested_slots value);
void use_bad_named(bad_named value);
void use_bad_inline(bad_inline value);
void use_bad_aggregate(bad_aggregate value);
void use_system(system_consumer value);
int independent(int value);
