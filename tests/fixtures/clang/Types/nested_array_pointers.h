/**
 * Feature: recursively grouped C array-pointer declarators preserve
 * pointer/array order and the immediate const qualifiers at each layer.
 */
typedef int (*(*row_table)[2])[3];

struct grouped_tables
{
    int (*(*table)[2])[3];
    const int (*(*readonly_elements)[2])[3];
    int (*const (*fixed_entries)[2])[3];
    int (*(*tables[4])[2])[3];
    int (*(*(*deep)[2])[3])[4];
};

void consume_grouped(struct grouped_tables* value);
void consume_table(int (*(*table)[2])[3]);
void consume_table_alias(row_table value);
int (*(*get_table(void))[2])[3];
