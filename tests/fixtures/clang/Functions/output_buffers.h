#ifndef BINDGEN_OUTPUT_BUFFERS_H
#define BINDGEN_OUTPUT_BUFFERS_H

typedef unsigned char *byte_destination;
typedef int byte_count;
typedef int *written_count;

int fill_bytes(unsigned char *data, int capacity, int *written);
int fill_reversed(int *written, int capacity, char *data);
int fill_alias(byte_destination data, byte_count capacity, written_count written);
int fill_readonly(const unsigned char *data, int capacity, int *written);
int fill_words(int *data, int capacity, int *written);
int fill_unsigned(unsigned char *data, unsigned int capacity, int *written);
int fill_const_count(unsigned char *data, int capacity, const int *written);
int fill_wrong_count(unsigned char *data, int capacity, unsigned int *written);
void fill_void(unsigned char *data, int capacity, int *written);
int fill_variadic(unsigned char *data, int capacity, int *written, ...);

#endif
