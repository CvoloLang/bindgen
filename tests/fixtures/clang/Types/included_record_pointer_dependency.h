/**
 * Feature: external named record pointers remain opaque even when the
 * included header supplies the complete record definition.
 */
struct external_context;
typedef struct external_context context_type;
typedef context_type* context_handle;
typedef const context_type* context_view;
typedef context_handle* context_slot;
typedef const context_handle fixed_context;
typedef fixed_context* context_const_slot;

union external_payload
{
    int integer;
    double number;
};
typedef union external_payload* payload_pointer;

struct external_complete
{
    int value;
};
typedef struct external_complete* complete_pointer;
typedef struct external_complete* unused_pointer;

typedef struct
{
    int value;
} anonymous_value;
typedef anonymous_value* anonymous_pointer;
