#ifndef BINDGEN_PERSISTENT_CALLBACK_FIXTURE_H
#define BINDGEN_PERSISTENT_CALLBACK_FIXTURE_H

typedef struct subscription subscription;
typedef int (*event_callback)(int value, void *context);

subscription *probe_subscribe(event_callback callback, void *context);
int probe_unsubscribe(subscription *token);
int probe_dispatch(void *context, int value);

#endif
