/**
 * Feature: recursively parse callable return declarators, including
 * callback typedefs, inline record fields, arrays and returned callbacks.
 * SQLite's xDlSym is one example of this native declaration shape.
 */
typedef void (*(*factory)(int))(void);
typedef int (*(*(*triple)(short))(int))(long);

struct callbacks
{
    void (*(*select)(int))(void);
    void (*(*slots[2])(int))(void);
};

extern void (*(*const fixed_factory)(int))(void);
void (*(*get_factory(void))(int))(void);
void consume(void (*(*callback)(int))(void));
void use_factory(factory value);
void use_triple(triple value);
void use_callbacks(struct callbacks* value);
