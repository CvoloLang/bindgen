/**
 * Feature: numeric macro result types are determined by Clang rather than
 * by the presence of floating literals. Undefined casts remain rejected.
 */
typedef float sample_float;
#define FLOAT_CAST ((float)2)
#define DOUBLE_CAST ((double)3)
#define TYPEDEF_CAST ((sample_float)5)
#define FLOAT_CAST_ALIAS FLOAT_CAST
#define INTEGER_CAST ((int)3.75)
#define INTEGER_CAST_ALIAS INTEGER_CAST
#define FLOAT_SIZE sizeof(1.0f)
#define FLOAT_CONDITIONAL (1 ? 0.25f : 2)
#define MIXED_CONDITIONAL (0 ? 0.25f : 2.0)
#define BAD_FLOAT_CAST ((int)1e100)
#define BAD_LITERAL_CAST ((int)1e100f)
#define FLOAT_COMPARISON (1.0 < 2.0)
#define LONG_DOUBLE_VALUE 1.0L
#define NONFINITE_VALUE (1.0 / 0.0)
#define AFTER_INVALID ((float)7)
