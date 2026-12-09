/**
 * Feature: evaluate typed integer macro expressions using native type
 * names, sizeof, _Alignof and enumerators in the original C target context.
 * Runtime expressions and incomplete native storage remain unsupported.
 */
typedef unsigned short sample_word;
typedef unsigned int sample_uint;

struct sample
{
    char tag;
    long value;
};

struct incomplete;

enum status
{
    STATUS_OK = 3,
    STATUS_FAIL = -2
};

enum
{
    ANON_VALUE = 11
};

int runtime_value(void);
extern int runtime_data;

#define LONG_SIZE sizeof(long)
#define POINTER_SIZE sizeof(void*)
#define RECORD_SIZE sizeof(struct sample)
#define RECORD_ALIGNMENT _Alignof(struct sample)
#define WORD_SIZE sizeof(sample_word)
#define SIZE_ALIAS (RECORD_SIZE + WORD_SIZE)
#define CAST_UINT ((sample_uint)-1)
#define CAST_BYTE ((unsigned char)257)
#define CAST_SBYTE ((signed char)-1)
#define CAST_WORD ((sample_word)65537)
#define CAST_SHORT ((short)-7)
#define CAST_LONG ((unsigned long)-1)
#define ENUM_ALIAS STATUS_OK
#define ENUM_SUM (STATUS_OK - STATUS_FAIL)
#define ANON_ALIAS (ANON_VALUE + 1)
#define INCOMPLETE_SIZE sizeof(struct incomplete)
#define INVALID_VOID_SIZE sizeof(void)
#define RUNTIME_CALL runtime_value()
#define RUNTIME_DATA runtime_data
#define UNKNOWN_NAME unknown_identifier
#define AFTER_INVALID (sizeof(int) + 1)
