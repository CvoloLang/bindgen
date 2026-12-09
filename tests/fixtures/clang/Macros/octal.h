/**
 * Feature: octal integer macros and their aliases retain their C numeric
 * value when emitted as decimal Cvolo constants.
 */
#define OCTAL_MODE 0755
#define OCTAL_NEGATIVE -010
#define OCTAL_WIDE 077LL
#define OCTAL_ALIAS OCTAL_MODE
#define OCTAL_SUM 010 + 07
#define OCTAL_MASK 010 | 03
#define OCTAL_REFERENCE OCTAL_MODE & 077
#define DECIMAL_MODE 755
#define HEX_MODE 0x755
