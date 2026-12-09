/**
 * Feature: C object macros preserve real token expansion and target
 * integer semantics. Invalid expressions cannot contaminate valid ones.
 */
#define BASE 1 + 2
#define UNGROUPED (BASE * 3)
#define GROUPED ((BASE) * 3)
#define PAREN (1 + 2)
#define FUNCTION(x) ((x) + 1)
#define ALIAS_FUNCTION FUNCTION
#define UNSIGNED_MASK (~0U)
#define WRAP (0xffffffffU + 1U)
#define WIDE_MASK (~0UL)
#define WIDE_SHIFT (1UL << 31)
#define HUGE_MASK (~0ULL)
#define MIXED (-1 < 1U)
#define OVERFLOW (2147483647 + 1)
#define BAD_SHIFT (1U << 32)
#define BAD_DIVISION (1 / 0)
#define BAD_ALIAS OVERFLOW
#define CONTINUED (1 + \
    2)
#define VALID_AFTER (3 * 4)
#define TEXT "value"
#define TEXT_ALIAS TEXT
