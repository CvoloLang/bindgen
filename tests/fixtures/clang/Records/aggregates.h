/**
 * Feature: generate named structs, nested records, fixed arrays and unions
 * without flattening or inventing their layouts.
 */
struct point
{
    int x;
    int y;
};

struct container
{
    struct point origin;
    int values[4];
};

union number
{
    int integer;
    float real;
};

void read_container(struct container* value);
void read_number(union number* value);
