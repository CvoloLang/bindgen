/**
 * Feature: included nested callbacks retain named delegate dependencies,
 * inline callable signatures and independent calling conventions.
 */
typedef int (*nested_leaf)(int value);
typedef nested_leaf nested_leaf_alias;
typedef nested_leaf_alias (*named_factory)(nested_leaf value);
typedef void (*inline_consumer)(int (*callback)(int));
typedef int (*(*inline_factory)(short value))(long value);
typedef void (*nested_slots)(nested_leaf* value);
typedef int (*bad_leaf)(int value, ...);
typedef void (*bad_named)(bad_leaf value);
typedef void (*bad_inline)(int (*value)(int, ...));
struct nested_value { int value; };
typedef void (*bad_aggregate)(int (*value)(struct nested_value));
typedef int (__attribute__((stdcall)) *system_leaf)(int value);
typedef void (*system_consumer)(system_leaf value);
