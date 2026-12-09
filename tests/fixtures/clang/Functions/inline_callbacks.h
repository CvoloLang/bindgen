/**
 * Feature: inline C function pointers in signatures become named native
 * delegates without changing the source model or colliding with typedefs.
 */
typedef int register_inline_callback_proc;

register_inline_callback_proc echo_id(register_inline_callback_proc value);
void register_inline(int (*callback)(int, void*), void* context);
void register_nested(int (*outer)(int (*inner)(int), int));
typedef void (*nested_handler)(void (*inner)(int));
void register_named(nested_handler handler);
