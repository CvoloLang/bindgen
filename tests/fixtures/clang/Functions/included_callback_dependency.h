/**
 * Feature: included callback typedefs retain callable identity, prototype
 * flags and native calling conventions from the effective Clang type tree.
 */
struct callback_context;
struct callback_value
{
    int value;
};

typedef int (*external_handler)(const int* value, struct callback_context* context);
typedef external_handler external_handler_alias;
typedef external_handler_alias external_handler_chain;
typedef external_handler* external_handler_slot;
typedef int external_function(int value);
typedef external_function* external_function_pointer;
typedef int (*external_unused)(double value);
typedef int (*external_legacy)();
typedef int (*external_variadic)(int value, ...);
typedef int (*external_aggregate)(struct callback_value value);
typedef int (__attribute__((stdcall)) *external_stdcall)(int value);
typedef int (__attribute__((fastcall)) *external_fastcall)(int value);
