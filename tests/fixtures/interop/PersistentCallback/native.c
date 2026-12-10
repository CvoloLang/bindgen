#include "native.h"
#include <stddef.h>

struct subscription
{
    event_callback callback;
    void *context;
    int attempts;
};

static subscription active;

subscription *probe_subscribe(event_callback callback, void *context)
{
    if (active.callback != NULL || callback == NULL || context == NULL)
        return NULL;

    active.callback = callback;
    active.context = context;
    active.attempts = 0;
    return &active;
}

int probe_unsubscribe(subscription *token)
{
    if (token != &active || active.callback == NULL)
        return -3;

    if (active.attempts++ == 0)
        return -7;

    active.callback = NULL;
    active.context = NULL;
    return 0;
}

int probe_dispatch(void *context, int value)
{
    if (active.callback == NULL || active.context != context)
        return -1;

    return active.callback(value, active.context);
}
