/**
 * Feature: preserve C floating literal types and exact rounded values
 * for decimal, exponent, hexadecimal and arithmetic macro expressions.
 */
#define SINGLE 1.25f
#define DOUBLE_VALUE 1.25
#define EXPONENT 1e3
#define SINGLE_EXPONENT 2E-3F
#define LEADING_DOT .5f
#define TRAILING_DOT 2.
#define HEX_FLOAT 0x1.2p-3f
#define HEX_DOUBLE 0x1.8p+2
#define FLOAT_BASE 0.1f
#define FLOAT_SUM (FLOAT_BASE + 0.2f)
#define DOUBLE_SUM (0.1 + 0.2)
#define MIXED_SUM (1.0f + 2.0)
#define FLOAT_ALIAS HEX_FLOAT
#define NEGATIVE_ZERO (-0.0f)
#define NEGATIVE_DOUBLE_ZERO (-0.0)
#define LONG_DOUBLE 1.0L
#define INFINITY_VALUE (1.0 / 0.0)
#define OVERFLOW_VALUE 1e100f
#define FLOAT_COMPARISON (1.0 < 2.0)
#define AFTER_INVALID 1.5f
#define INTEGER_HEX 0x1e3
#define TEXT "1e3"
#define TEXT_ALIAS TEXT
