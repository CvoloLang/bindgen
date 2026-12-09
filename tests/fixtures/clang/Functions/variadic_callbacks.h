/**
 * Feature: variadic callbacks retain their fixed parameters and variadic flag.
 * Unsupported delegate signatures fail in strict mode and are omitted with
 * their dependent declarations in partial mode (CVLX2003 / CVLX2010).
 */
typedef int (*log_callback)(const char*, ...);
typedef log_callback log_alias;
typedef int (*log_array[2])(const char*, ...);

struct log_table
{
    int (*write)(const char*, ...);
};

void register_named(log_alias callback);
void register_inline(int (*callback)(const char*, ...));
void register_nested(void (*outer)(int (*inner)(const char*, ...)));
void use_array(log_array* callbacks);
void use_table(struct log_table* table);
int (*get_logger(void))(const char*, ...);

typedef int (*plain_callback)(int);
void register_plain(plain_callback callback);
int log_message(const char* format, ...);
int add(int left, int right);
