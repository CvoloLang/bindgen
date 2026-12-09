/**
 * Feature: import externally linked declarations and retain raw variadic
 * signatures without inventing a variadic forwarding wrapper.
 */
static inline int internal_helper(int value)
{
    return value;
}

int public_function(int value);
int log_message(const char* format, ...);
