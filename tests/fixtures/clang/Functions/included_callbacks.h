/**
 * Feature: referenced included callbacks become native delegates; direct
 * aliases share their underlying delegate. Unsupported callable signatures
 * remain subject to the normal ABI validator.
 */
#include "included_callback_dependency.h"

void register_handler(external_handler_chain value);
external_handler get_handler(void);
void register_slot(external_handler_slot value);
void register_function_pointer(external_function_pointer value);

struct callback_table
{
    external_handler_alias callback;
};
void use_table(struct callback_table* value);

void register_legacy(external_legacy value);
void register_variadic(external_variadic value);
void register_aggregate(external_aggregate value);
void register_stdcall(external_stdcall value);
void register_fastcall(external_fastcall value);
int independent(int value);
