/**
 * Feature: native direct-return resource lifecycle with observable counters.
 */
typedef struct probe_owner probe_owner;

probe_owner* probe_create(int available);
void probe_destroy(probe_owner* value);
int probe_created(void);
int probe_destroyed(void);
int probe_text(const char* value);
