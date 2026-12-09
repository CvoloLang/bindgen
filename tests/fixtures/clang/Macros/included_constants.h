/**
 * Feature: resolve included and standard integer macro dependencies using
 * Clang's target preprocessor, without exporting unrelated definitions.
 */
#include <stdint.h>
#include "macro_dependencies.h"

#define LOCAL_CHAIN (INCLUDED_CHAIN * 2)
#define LOCAL_FLOAT (INCLUDED_FLOAT + 0.5f)
#define LOCAL_TEXT INCLUDED_TEXT " text"
#define LOCAL_MAX32 UINT32_MAX
#define LOCAL_MAX64 UINT64_MAX
#define LOCAL_MIN64 INT64_MIN
#define LOCAL_SIZE_MAX SIZE_MAX
#define LOCAL_UINT64 UINT64_C(0xffff)
#define LOCAL_INT64 INT64_C(42)
#define LOCAL_UINT32 UINT32_C(4000000000)
#define LOCAL_MAX UINTMAX_C(99)
#define LOCAL_BUILTIN __SIZEOF_POINTER__
#define LOCAL_BAD INCLUDED_BROKEN
#define LOCAL_CALL INCLUDED_FUNCTION(2)
#define LOCAL_RUNTIME INCLUDED_RUNTIME
#define LOCAL_LINE INCLUDED_LINE
#define LOCAL_UNKNOWN UINT128_C(1)
#define LOCAL_INVALID UINT64_C(18446744073709551616)
#define LOCAL_AFTER 17
