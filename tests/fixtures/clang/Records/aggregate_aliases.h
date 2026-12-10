/**
 * Feature: verified integer-class aggregate transport also accepts
 * declared scalar typedef chains, without admitting other record shapes.
 */
typedef int signed_word;
typedef signed_word word_alias;
typedef long long wide_word;
typedef float real_word;
typedef int* pointer_word;

struct alias_pair
{
    word_alias a;
    signed_word b;
};

struct alias_large
{
    wide_word a;
    wide_word b;
    wide_word c;
};

struct alias_split
{
    wide_word a;
    wide_word b;
};

struct alias_float
{
    real_word value;
};

struct alias_pointer
{
    pointer_word value;
};

struct __attribute__((packed)) alias_packed
{
    unsigned char tag;
    word_alias value;
};

struct alias_pair bump_alias_pair(struct alias_pair value);
struct alias_large bump_alias_large(struct alias_large value);
struct alias_split bump_alias_split(struct alias_split value);
struct alias_float bump_alias_float(struct alias_float value);
struct alias_pointer bump_alias_pointer(struct alias_pointer value);
struct alias_packed bump_alias_packed(struct alias_packed value);

struct opaque_token;

struct pointer_large
{
    int* data;
    void* context;
    int count;
};

struct opaque_pointer
{
    struct opaque_token* handle;
};

struct void_pointer
{
    void* context;
};

struct pointer_split
{
    int* data;
    int count;
};

struct nested_pointer
{
    int** data;
};

struct array_pointer
{
    int (*data)[4];
};

typedef int (*callback_word)(int value);
struct callback_field
{
    callback_word callback;
};

struct pointer_large bump_pointer_large(struct pointer_large value);
struct opaque_pointer bump_opaque_pointer(struct opaque_pointer value);
struct void_pointer bump_void_pointer(struct void_pointer value);
struct pointer_split bump_pointer_split(struct pointer_split value);
struct nested_pointer bump_nested_pointer(struct nested_pointer value);
struct array_pointer bump_array_pointer(struct array_pointer value);
struct callback_field bump_callback_field(struct callback_field value);
extern struct pointer_large pointer_global;
