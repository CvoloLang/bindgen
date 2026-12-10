#ifndef MULTI_HEADER_TYPES_H
#define MULTI_HEADER_TYPES_H
#include "multi_header_external.h"

#define INCLUDED_MACRO 29
typedef int (*library_callback)(int);
typedef enum
{
    LIBRARY_OK = 0,
    LIBRARY_ERROR = 1
} library_result;

struct library_record
{
    library_callback callback;
    struct external_record* context;
};
#endif
