/**
 * Feature: named C tags declared inside aggregates are imported as concrete
 * native types, including deeper nesting, unions and enumerations.
 */
struct envelope
{
    struct payload
    {
        struct point
        {
            int x;
            int y;
        } origin;

        int size;
    } data;

    union number
    {
        int integer;
        float real;
    } value;

    enum status
    {
        STATUS_IDLE = 0,
        STATUS_READY = 1
    } state;
};

void use_envelope(struct envelope* value);
void use_payload(struct payload* value);
void use_point(struct point* value);
void use_number(union number* value);
enum status get_status(void);
