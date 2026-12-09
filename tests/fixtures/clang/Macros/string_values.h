/**
 * Feature: C narrow text macros retain Clang-expanded bytes, adjacent
 * literals, aliases and supported escapes without inventing binary strings.
 */
#define EMPTY ""
#define PREFIX "hello"
#define CONCAT PREFIX ", " "world"
#define PAREN_TEXT (CONCAT)
#define TEXT_ALIAS PAREN_TEXT
#define ESCAPES "a\nb\tc\r\"\\"
#define OCTAL_TEXT "\101\102"
#define HEX_TEXT "\x41" "B"
#define UTF8_TEXT "\303\251"
#define UNICODE_TEXT "Привет"
#define PUNCTUATION "#{} __name(x) sizeof defined"
#define QUOTED_TEXT "it's 'A'"
#define EMBEDDED_NUL "a\0b"
#define BINARY_TEXT "\xff"
#define CONTROL_TEXT "\a"
#define WIDE_TEXT L"wide"
#define BAD_ESCAPE "\q"
#define POINTER_EXPR ("text" + 1)
#define BAD_ALIAS BINARY_TEXT
#define AFTER_INVALID "ok"
#define NUMBER 7
