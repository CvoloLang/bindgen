/**
 * Feature: validate explicit ownership of direct native pointer returns.
 * Distinct opaque types must not match after lowering to void pointers.
 */
typedef struct item item;
typedef struct other other;
typedef item* item_pointer;

item* create_item(void);
item_pointer create_alias(void);
const item* get_const_item(void);
int get_number(void);
void release_item(item* value);
void release_other(other* value);
int release_status(item* value);
void release_extra(item* value, int flags);
void release_variadic(item* value, ...);
extern int selected_global;
