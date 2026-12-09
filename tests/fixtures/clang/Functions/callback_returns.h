/**
 * Feature: functions returning anonymous function pointers and pointers
 * to arrays retain their complete return type and their own parameters.
 */
int (*get_handler(int value))(int);
int (*get_nested_handler(void (*notify)(int)))(int);
int (**get_slot(void))(int);
int (*get_row(void))[4];
