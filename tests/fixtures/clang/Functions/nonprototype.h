/**
 * Feature: distinguish C11 non-prototype callables from zero-argument
 * prototypes; retain complete redeclarations and reject unknown arity.
 */
int legacy();
int modern(void);
int upgraded();
int upgraded(int value);
int reverse(int value);
int reverse();
int (*legacy_factory())(int);
int (*modern_factory(void))(int);
int (*legacy_return(void))();

typedef int (*legacy_callback)();
typedef int (*modern_callback)(void);
typedef legacy_callback legacy_alias;
struct legacy_holder
{
    legacy_alias callback;
};
struct legacy_inline
{
    int (*callback)();
};
void use_legacy(legacy_callback callback);
void use_holder(struct legacy_holder* holder);
void use_inline_holder(struct legacy_inline* holder);
void register_inline(int (*callback)());
void register_nested(void (*callback)(int (*)()));
void use_modern(modern_callback callback);
int independent(int value);
