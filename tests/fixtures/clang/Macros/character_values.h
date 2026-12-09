/**
 * Feature: ordinary C character constants have type int, not char/nchar.
 * Preserve target-dependent values and reject unsupported multi-character
 * and wide literals without affecting independent constants.
 */
#define LETTER 'A'
#define NEWLINE '\n'
#define OCTAL_CHAR '\101'
#define HEX_CHAR '\x41'
#define HIGH_BYTE '\xff'
#define ZERO_CHAR '\0'
#define APOSTROPHE '\''
#define BACKSLASH '\\'
#define DOUBLE_QUOTE '"'
#define HASH_CHAR '#'
#define BRACE_CHAR '{'
#define DOT_CHAR '.'
#define CHAR_ALIAS LETTER
#define CHAR_EXPRESSION (LETTER + 1)
#define CHAR_FLOAT (LETTER + 0.5)
#define MULTI_CHAR 'ab'
#define FOUR_CHAR 'abcd'
#define WIDE_CHAR L'A'
#define BAD_ESCAPE '\q'
#define AFTER_CHAR 'Z'
#define QUOTED_TEXT "it's 'A'"
