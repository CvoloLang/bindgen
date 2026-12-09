/**
 * Feature: fixed arrays of anonymous function pointers preserve dimensions
 * and use named native delegates in emitted aggregate fields and aliases.
 */
typedef int (*handler_array[3])(int);

struct callback_arrays
{
    int (*entries[2][3])(int);
    int (**slots[4])(int);
};

void use_arrays(struct callback_arrays* value);
void use_array_alias(handler_array* value);
