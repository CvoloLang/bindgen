#ifndef MULTI_HEADER_CONSTANTS_H
#define MULTI_HEADER_CONSTANTS_H
#if 0
#define LIBRARY_INACTIVE 1
#endif

/** @brief A limit based on an unselected header dependency. */
#define LIBRARY_LIMIT (EXTERNAL_BASE + 2)
#define LIBRARY_WIDE 64UL
#define LIBRARY_LABEL "multi-header"
#undef LIBRARY_REDEFINED
#define LIBRARY_REDEFINED 31
#define LIBRARY_TEMPORARY 55
#undef LIBRARY_TEMPORARY
#define LIBRARY_FUNCTION(x) (x)
#endif
