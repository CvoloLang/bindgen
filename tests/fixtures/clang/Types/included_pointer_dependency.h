/**
 * Feature: native pointer typedefs declared outside the input header.
 * Unused declarations must not become exported bindings.
 */
typedef unsigned long* included_words;
typedef const int included_const_int;
typedef included_const_int* included_readonly;
typedef included_readonly included_chain;
typedef included_chain* included_slot;
typedef const included_chain included_fixed;
typedef included_fixed* included_const_slot;
typedef double* included_unused;
typedef int (*included_callback)(int);
typedef int* included_aligned __attribute__((aligned(16)));
typedef included_aligned included_aligned_chain;
int dependency_function(void);
