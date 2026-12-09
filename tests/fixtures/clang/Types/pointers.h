/**
 * Feature: preserve native pointer depth and const qualification in the model,
 * lower opaque handles and nested pointers to the supported Cvolo ABI types.
 */
struct opaque_handle;
void consume(const int* values);
void output_address(int** value);
void output_nested(void*** value);
void use_handle(struct opaque_handle* handle);
void consume_array(const int values[4]);
