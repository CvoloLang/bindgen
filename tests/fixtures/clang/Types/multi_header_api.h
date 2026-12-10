#ifndef MULTI_HEADER_API_H
#define MULTI_HEADER_API_H
#include "multi_header_types.h"
library_result library_read(struct library_record* value);
void library_write(struct library_record* value);
static inline int library_internal(int value)
{
    return value;
}
#endif
