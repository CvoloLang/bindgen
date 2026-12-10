#ifndef BINDGEN_PERSISTENT_CALLBACKS_H
#define BINDGEN_PERSISTENT_CALLBACKS_H

typedef struct subscription subscription;
typedef subscription subscription_alias;
typedef struct other_subscription other_subscription;
typedef int (*event_callback)(int value, void *context);
typedef int (*reverse_callback)(void *context, int value);

subscription *subscribe(event_callback callback, void *context);
subscription_alias *subscribe_reversed(void *context, reverse_callback callback);
void *subscribe_raw(event_callback callback, void *context);
subscription *subscribe_extra(event_callback callback, void *context, int flags);
int unsubscribe(subscription *token);
int unsubscribe_alias(subscription_alias *token);
int unsubscribe_other(other_subscription *token);
void unsubscribe_void(subscription *token);
int unsubscribe_const(const subscription *token);
int unsubscribe_extra(subscription *token, int flags);
int unsubscribe_variadic(subscription *token, ...);

int unregister_subscribe_slot(void);

#endif
