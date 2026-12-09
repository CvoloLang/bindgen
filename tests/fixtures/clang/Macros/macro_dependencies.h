/**
 * Feature: included object macros may serve as constant dependencies,
 * but their names are not exported by the input header's bindings.
 */
#define INCLUDED_BASE 11
#define INCLUDED_CHAIN (INCLUDED_BASE + 2)
#define INCLUDED_FLOAT 0.25f
#define INCLUDED_TEXT "included"
#define INCLUDED_BROKEN unknown_identifier
#define INCLUDED_FUNCTION(x) ((x) + 1)
#define INCLUDED_RUNTIME runtime_value()
#define INCLUDED_LINE __LINE__
