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
