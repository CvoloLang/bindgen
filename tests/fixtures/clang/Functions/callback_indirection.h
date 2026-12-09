/**
 * Feature: pointers to function pointers preserve indirection and qualifiers,
 * including named callback aliases and fixed arrays of named callbacks.
 */
typedef int (*handler)(int);
typedef handler handler_alias;
typedef int (**handler_slot)(int);
typedef int (*const* const_handler_slot)(int);

struct handler_table
{
    handler entries[3];
    handler_alias aliases[2];
    handler* slot;
    int (**direct_slot)(int);
};

void use_table(struct handler_table* table);
void use_named_slot(handler* slot);
void use_alias_slot(handler_alias* slot);
void use_direct_slot(int (**slot)(int));
void use_const_slot(int (*const* slot)(int));
void use_typedef_slot(handler_slot slot);
void use_const_typedef_slot(const_handler_slot slot);
handler get_handler(void);
