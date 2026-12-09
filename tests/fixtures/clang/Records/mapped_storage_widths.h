/**
 * Feature: layout preview validates mapped field widths against Clang,
 * including target-specific long, enum, callback, aliases and fixed arrays.
 * A legal but nonstandard uint8_t typedef deliberately conflicts with the
 * mapper's fixed-width standard name to exercise mismatch handling.
 */
typedef unsigned short uint8_t;
typedef uint8_t wrong_alias;
typedef long native_long;
typedef native_long native_long_alias;
typedef int (*handler)(int);

enum status
{
    STATUS_IDLE = 0,
    STATUS_READY = 1
};

struct valid
{
    native_long_alias values[2];
    enum status state;
    handler callback;
    void* context;
};

struct wrong
{
    uint8_t code;
};

struct wrong_array
{
    wrong_alias values[3];
};

struct embedding
{
    struct wrong value;
};

struct pointer_only
{
    struct wrong* value;
};

void use_valid(struct valid* value);
void use_wrong(struct wrong* value);
void use_wrong_array(struct wrong_array* value);
void use_embedding(struct embedding* value);
void use_pointer_only(struct pointer_only* value);
struct wrong get_wrong(void);
