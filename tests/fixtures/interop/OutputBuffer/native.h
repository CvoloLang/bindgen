#ifndef BINDGEN_OUTPUT_BUFFER_FIXTURE_H
#define BINDGEN_OUTPUT_BUFFER_FIXTURE_H

unsigned char *probe_storage(void);
int probe_fill(unsigned char *data, int capacity, int *written);

#endif
