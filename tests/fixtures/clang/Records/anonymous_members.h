/**
 * Feature: C11 anonymous struct and union members keep their physical
 * aggregate storage. IndirectFieldDecl lookup aliases are not extra fields.
 * Synthetic field names avoid collisions with actual field names.
 */
struct envelope
{
    char tag;

    union
    {
        int integer;

        struct
        {
            short low;
            short high;
        };
    };

    struct
    {
        int x;
        int y;
    };

    int anonymous_1;
};

union overlay
{
    struct
    {
        int first;
        int second;
    };

    long long whole;
};

struct bad
{
    union
    {
        unsigned flags : 3;
        int value;
    };
};

struct bad_parent
{
    struct bad child;
};

struct unnamed_bitfield
{
    unsigned : 3;
    int value;
};

void use_envelope(struct envelope* value);
void use_overlay(union overlay* value);
void use_bad_parent(struct bad_parent* value);
void use_unnamed_bitfield(struct unnamed_bitfield* value);
