#ifndef BINDGEN_CALL_CALLBACKS_H
#define BINDGEN_CALL_CALLBACKS_H

typedef void *context_pointer;
typedef int (*visit_callback)(int value, void *context);
typedef int (*reverse_callback)(void *context, int value);
typedef int (*const_callback)(int value, const void *context);

int invoke(visit_callback callback, void *context);
int invoke_reversed(void *context, reverse_callback callback);
int invoke_alias_context(visit_callback callback, context_pointer context);
int invoke_scalar(int callback, void *context);
int invoke_const_context(visit_callback callback, const void *context);
int invoke_typed_context(visit_callback callback, int *context);
int invoke_const_callback(const_callback callback, void *context);
int invoke_variadic(visit_callback callback, void *context, ...);

#endif
