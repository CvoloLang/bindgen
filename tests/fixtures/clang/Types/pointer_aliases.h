/**
 * Feature: pointer typedef chains retain their names and unsafe ABI flags.
 * Extra pointer levels remain visible even when hidden behind a typedef.
 */
typedef int* int_pointer;
typedef int_pointer pointer_alias;
typedef pointer_alias* pointer_slot;
typedef int row_values[4];
typedef unsigned int item_id;

pointer_alias acquire_pointer(void);
void use_pointer(pointer_alias value);
void use_slot(pointer_slot slot);
void output_pointer(pointer_alias* value);
void output_const_pointer(const pointer_alias* value);
void use_row(row_values* row);
item_id next_id(item_id value);
