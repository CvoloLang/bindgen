/**
 * Feature: validate status-returning owned output parameters before ABI lowering.
 * The output slot must be writable and the release must preserve native identity.
 */
typedef struct item item;
typedef struct other other;
typedef item* item_pointer;

int open_item(int flags, item** result);
int open_alias(item_pointer* result);
int open_const_item(const item** result);
int open_const_slot(item* const* result);
int open_triple(item*** result);
void open_void(item** result);
int close_item(item* value);
int close_other(other* value);
void close_void(item* value);
int close_extra(item* value, int flags);
int close_variadic(item* value, ...);
