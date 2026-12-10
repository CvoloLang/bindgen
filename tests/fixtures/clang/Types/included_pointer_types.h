/**
 * Feature: resolve referenced ordinary pointer typedefs in included C headers
 * without importing unrelated symbols or guessing unsupported callable types.
 */
#include "included_pointer_dependency.h"

struct included_fields
{
    included_chain data;
    included_slot slots;
};

included_words get_words(void);
void use_chain(included_chain value);
void use_chain_address(included_chain* value);
void use_const_slot(included_const_slot value);
void use_fields(struct included_fields* value);
typedef included_chain local_chain;
void use_local(local_chain value);
void use_included_callback(included_callback callback);
void unsupported_aligned(included_aligned_chain value);
