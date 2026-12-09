/**
 * Feature: named fields provide native type designators for anonymous
 * aggregate layout probes, including arrays, pointers and deeper nesting.
 * Anonymous members without a nameable designator remain opaque in preview.
 */
struct envelope
{
    unsigned char tag;
    struct __attribute__((packed))
    {
        unsigned char kind;
        int value;
    } payload;
    union __attribute__((aligned(8)))
    {
        int integer;
        float real;
    } items[2][3];
    struct
    {
        unsigned char tag;
        struct
        {
            int value;
        } inner;
    } *pointer;
};

typedef struct
{
    struct
    {
        int x;
        int y;
    } point;
} box;

struct hidden
{
    union
    {
        int integer;
        float real;
    };
};

void use_envelope(struct envelope* value);
void use_box(box* value);
void use_hidden(struct hidden* value);
