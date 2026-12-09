/**
 * Feature: anonymous records with named fields receive collision-safe names.
 * A shared declaration retains one type for every field, with original
 * array dimensions and pointer indirection.
 */
struct envelope
{
    struct
    {
        int x;
        union
        {
            int integer;
            float real;
        } value;
    } point;

    union
    {
        int integer;
        float real;
    } items[3], item;

    struct
    {
        int value;
    } *pointer;
};

struct envelope_point_record
{
    int existing;
};

typedef struct
{
    struct
    {
        int x;
        int y;
    } embedded;
} box;

struct unsupported
{
    union
    {
        unsigned flags : 3;
        float real;
    };
};

struct bad_child
{
    struct
    {
        unsigned flags : 3;
    } bits;
};

struct bad_parent
{
    struct bad_child child;
};

void use_envelope(struct envelope* value);
void use_existing(struct envelope_point_record* value);
void use_box(box* value);
void use_unsupported(struct unsupported* value);
void use_bad_parent(struct bad_parent* value);
