#ifndef BINDGEN_OUTPUT_BUFFER_FIXTURE_H
#define BINDGEN_OUTPUT_BUFFER_FIXTURE_H

unsigned char *probe_storage(void);
int probe_fill(unsigned char *data, int capacity, int *written);

typedef struct buffer_context buffer_context;

buffer_context *probe_create_context(void);
int probe_transform(buffer_context *context, int capacity, const unsigned char *source, unsigned char *data, int length, int *written, int status);

int probe_read(buffer_context *token, int length, int value, const unsigned char *data);
int probe_read_calls(void);

#endif
