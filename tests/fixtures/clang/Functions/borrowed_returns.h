/**
 * Feature: validate borrowed read-only pointer returns and owner invalidations.
 * Distinct native owner identities must survive opaque pointer lowering.
 */
typedef struct owner owner;
typedef struct other other;

owner* create_owner(void);
void destroy_owner(owner* value);
int open_owner(owner** result);
int close_owner(owner* value);
const unsigned char* read_text(owner* value, int index);
const unsigned char* read_const_owner(const owner* value);
const int* read_int_view(owner* value);
unsigned char* read_mutable(owner* value);
int read_scalar(owner* value);
const unsigned char** read_nested(owner* value);
const unsigned char* read_other(other* value);
void advance(int flags, owner* value);
void change_other(other* value);
void advance_variadic(owner* value, ...);
int try_copy_borrowed_bytes(void);
int owner_handle_address(void);
int try_copy_read_text_bytes(void);
