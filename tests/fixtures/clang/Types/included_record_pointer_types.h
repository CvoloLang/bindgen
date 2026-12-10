/**
 * Feature: referenced external named record pointer typedefs preserve
 * aliases, pointer depth and const qualification without importing layout.
 */
#include "included_record_pointer_dependency.h"

context_handle create_context(void);
void read_context(context_view value);
void use_context_slot(context_slot value);
void use_const_slot(context_const_slot value);
payload_pointer get_payload(void);
complete_pointer get_complete(void);

struct outer
{
    context_handle context;
    payload_pointer payload;
};
void use_outer(struct outer* value);

void bad_value(struct external_complete value);
void bad_anonymous(anonymous_pointer value);
