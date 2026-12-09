/**
 * Feature: externally linked pointers and callbacks preserve object const,
 * pointee qualifiers, typedef identity and callable ABI validation.
 */
typedef int (*handler)(int);
typedef handler handler_alias;
typedef const handler fixed_handler;
typedef int* int_pointer;
struct opaque;
struct pair { int a; int b; };
extern int* writable;
extern const int* readonly_target;
extern int* const readonly_slot;
extern const int_pointer typedef_fixed;
extern int** nested;
extern struct opaque* handle;
extern struct pair* pair_pointer;
extern handler hook;
extern handler_alias alias_hook;
extern fixed_handler fixed_hook;
extern int (*inline_hook)(int);
extern int (*const inline_fixed)(const int*);
extern int (*legacy)();
extern int (*variadic)(int, ...);
extern int (*aggregate_callback)(struct pair);
extern int (*matrix)[4];
extern int* volatile volatile_slot;
extern int unrelated;
