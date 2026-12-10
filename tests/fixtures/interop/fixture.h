#ifndef BINDGEN_INTEROP_FIXTURE_H
#define BINDGEN_INTEROP_FIXTURE_H

#define FIXTURE_TEXT "Bind" "gen"
#define FIXTURE_TEXT_ALIAS FIXTURE_TEXT
#define FIXTURE_EMPTY_TEXT ""
#define FIXTURE_ESCAPED_TEXT "A\nB"

typedef int (*fixture_transform)(int value);

extern const int fixture_version;
extern int fixture_counter;
extern int* fixture_pointer;
extern fixture_transform fixture_callback;
extern int fixture_values[4];
extern const int fixture_readonly_values[3];
int fixture_values_size(void);
int fixture_read_value(int index);
void fixture_bump_values(void);
int fixture_read_pointer(void);
int fixture_call_stored(int value);
int fixture_read_counter(void);
void fixture_bump_counter(void);

int fixture_add(int left, int right);
int fixture_apply(fixture_transform transform, int value);

typedef struct
{
    int a;
    int b;
} fixture_pair;

typedef struct
{
    int a;
    int b;
    int c;
    int d;
    int e;
    int f;
    int g;
} fixture_info;

struct fixture_state
{
    int a;
    int b;
    int c;
};

extern struct fixture_state fixture_state_value;
extern const struct fixture_state fixture_fixed_state;
int fixture_state_size(void);
int fixture_read_state(void);
void fixture_bump_state(void);

fixture_pair fixture_bump_pair(fixture_pair value);
fixture_info fixture_make_info(int start);
fixture_info fixture_bump_info(fixture_info value);

typedef int fixture_signed_word;
typedef fixture_signed_word fixture_word_alias;

typedef struct
{
    fixture_word_alias a;
    fixture_signed_word b;
} fixture_alias_pair;

fixture_alias_pair fixture_bump_alias_pair(fixture_alias_pair value);

typedef int* fixture_data_pointer;

typedef struct
{
    fixture_data_pointer data;
} fixture_pointer_box;

typedef struct
{
    int* data;
    void* context;
    int count;
} fixture_pointer_large;

fixture_pointer_box fixture_replace_pointer(fixture_pointer_box value, int* replacement);
fixture_pointer_large fixture_update_pointer_large(fixture_pointer_large value, int* replacement);

typedef struct
{
    fixture_pair pair;
} fixture_nested_small;

typedef struct
{
    struct fixture_state inner;
    long long total;
} fixture_nested_large;

fixture_nested_small fixture_bump_nested_small(fixture_nested_small value);
fixture_nested_large fixture_bump_nested_large(fixture_nested_large value);

typedef struct
{
    int values[2];
} fixture_array_small;

typedef struct
{
    fixture_pair values[3];
} fixture_array_large;

fixture_array_small fixture_bump_array_small(fixture_array_small value);
fixture_array_large fixture_bump_array_large(fixture_array_large value);

typedef enum fixture_mode
{
    fixture_mode_negative = -7,
    fixture_mode_positive = 42
} fixture_mode;

typedef enum fixture_state_code
{
    fixture_state_code_initial = 1,
    fixture_state_code_ready = 200
} fixture_state_code;

typedef struct
{
    fixture_mode mode;
    fixture_state_code code;
} fixture_enum_box;

fixture_enum_box fixture_update_enum_box(fixture_enum_box value);

typedef struct
{
    float value;
    int count;
} fixture_mixed_float;

typedef struct
{
    double a;
    double b;
    double c;
} fixture_large_double;

fixture_mixed_float fixture_bump_mixed_float(fixture_mixed_float value);
fixture_large_double fixture_bump_large_double(fixture_large_double value);

typedef struct
{
    fixture_transform callback;
} fixture_callback_box;

fixture_callback_box fixture_replace_callback(fixture_callback_box value, fixture_transform replacement);

typedef union
{
    long long integer;
    double real;
} fixture_number;

typedef union
{
    fixture_info info;
    long long integer;
} fixture_large_union;

fixture_number fixture_bump_number(fixture_number value);
fixture_large_union fixture_bump_large_union(fixture_large_union value);

#endif
