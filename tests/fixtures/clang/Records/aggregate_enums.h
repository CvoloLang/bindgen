/**
 * Feature: native by-value aggregates preserve enum identity and verify
 * compatible integer storage, including short enum compilation modes.
 */
enum signed_mode
{
    signed_negative = -7,
    signed_positive = 42
};

enum unsigned_mode
{
    unsigned_initial = 1,
    unsigned_ready = 200
};

typedef enum unsigned_mode mode_alias;

struct enum_signed
{
    enum signed_mode mode;
};

struct enum_unsigned
{
    mode_alias mode;
};

struct enum_array
{
    enum signed_mode modes[8];
};

struct enum_split
{
    long long value;
    enum signed_mode mode;
};

struct __attribute__((packed)) enum_packed
{
    unsigned char tag;
    enum signed_mode mode;
};

struct enum_signed bump_enum_signed(struct enum_signed value);
struct enum_unsigned bump_enum_unsigned(struct enum_unsigned value);
struct enum_array bump_enum_array(struct enum_array value);
struct enum_split bump_enum_split(struct enum_split value);
struct enum_packed bump_enum_packed(struct enum_packed value);
extern struct enum_signed enum_global;
