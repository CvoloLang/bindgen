/**
 * Feature: macro integer suffix normalization preserves native identifiers,
 * quoted strings, and aliases to both literal kinds.
 */
#define FULL_VALUE 42ULL
#define FULL_ALIAS FULL_VALUE
#define REVERSE_SUFFIX 43LLU
#define HEX_SUFFIX 0x2aLLU
#define SIGNED_SUFFIX 44LL
#define FULL_TEXT "FULL_VALUE"
#define NULL_TEXT "NULL"
#define TEXT_ALIAS FULL_TEXT
#define SUFFIX_TEXT "FULL_VALUE + 42ULL"
