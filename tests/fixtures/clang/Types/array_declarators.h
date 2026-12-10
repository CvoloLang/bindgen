/**
 * Feature: C array dimensions and parenthesized pointer declarators retain
 * their original nesting in the binding model and Cvolo type spelling.
 */
struct array_fields
{
    int matrix[2][3];
    int volume[2][3][4];
    int* addresses[5];
    int (*row)[4];
    int (*rows[2])[3];
    const int (*const_rows[2][4])[3];
    int (**slots[5])[6];
    int (*const fixed[2])[3];
};

void use_arrays(struct array_fields* fields);
void consume_matrix(int values[2][3]);
void consume_row(int (*row)[4]);
void consume_const_row(const int (*row)[4]);
void consume_row_address(int (**row)[4]);

typedef int (*row_array[2])[3];
void consume_rows(int (*rows[2])[3]);
void consume_row_array(row_array rows);
