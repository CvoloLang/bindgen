/**
 * Feature: integer comparison and conditional object macros retain Clang's
 * target-dependent value and type. Invalid expressions are not emitted.
 */
#define CHECK_EQ (2 == 2)
#define CHECK_NE (2 != 2)
#define CHECK_LE (2 <= 3)
#define CHECK_GE (3 >= 2)
#define CHECK_LOGICAL ((2 >= 1) && (1 != 0))
#define NATIVE_WIDTH ((sizeof(long) == 8) ? 64U : 32U)
#define WIDTH_ALIAS NATIVE_WIDTH
#define MIXED_SIGN (1 ? -1 : 1U)
#define BAD_ASSIGNMENT (1 = 2)
#define BAD_CONDITIONAL (1 ? 2 :)
#define BAD_CALL unknown_function(1)
