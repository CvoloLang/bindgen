/**
 * Feature: native direct-return resource lifecycle with observable counters.
 */
void* probe_create(int available);
void probe_destroy(void* value);
int probe_created(void);
int probe_destroyed(void);
