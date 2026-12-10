/**
 * Feature: explicit included declaration selection does not import
 * unrelated headers or internal linkage functions.
 */
#include "multi_header_types.h"
#include "multi_header_api.h"
#include "multi_header_constants.h"
#include "multi_header_override.h"
#define ENTRY_MACRO 17
int entry_function(int value);
