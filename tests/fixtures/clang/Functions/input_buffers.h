#ifndef BINDGEN_INPUT_BUFFERS_H
#define BINDGEN_INPUT_BUFFERS_H

typedef const unsigned char *byte_view;
typedef int byte_count;

int read_bytes(const unsigned char *data, int length);
int read_reversed(int length, const char *data);
int read_alias(byte_view data, byte_count length);
int write_bytes(unsigned char *data, int length);
int read_words(const int *data, int length);
int read_unsigned(const unsigned char *data, unsigned int length);
int read_nested(const unsigned char **data, int length);
int read_variadic(const unsigned char *data, int length, ...);

typedef struct buffer_context buffer_context;

buffer_context *create_context(void);
int read_context(buffer_context *context, int length, int value, const unsigned char *data);
int read_unknown(const unsigned char *data, int length, int *unknown);

#endif
