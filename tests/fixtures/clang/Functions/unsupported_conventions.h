/**
 * Feature: unsupported or ambiguous calling conventions fail closed.
 * Compiler target: i686-pc-windows-msvc.
 * Strict: CVLX2003. Partial: CVLX2010, including dependent declarations.
 */
typedef int (__attribute__((fastcall)) *fast_handler)(int);
typedef fast_handler fast_alias;

int __attribute__((fastcall)) fast_call(int value);
void register_fast(fast_alias callback);
void register_inline_fast(int (__attribute__((fastcall)) *callback)(int));
typedef void (*nested_fast)(int (__attribute__((fastcall)) *)(int));
void register_nested(nested_fast callback);
int (__attribute__((stdcall)) *get_handler(void))(int);
int independent(int value);
