/**
 * Feature: callable conventions belong to their own C signatures.
 * Compiler target: i686-pc-windows-msvc.
 */
typedef int (__attribute__((stdcall)) *system_handler)(int);
typedef void (*outer_handler)(int (__attribute__((stdcall)) *)(int));
typedef int stdcall_count;

int __attribute__((cdecl)) c_call(int value);
int __attribute__((stdcall)) system_call(int value);
void register_inline(int (__attribute__((stdcall)) *callback)(int));
void __attribute__((stdcall)) register_system(int (__attribute__((cdecl)) *callback)(int));
void register_outer(outer_handler callback);
stdcall_count echo_count(stdcall_count value);
