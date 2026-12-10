#include "native.h"
#include <stddef.h>

static int on_event(int value, void *context)
{
    return context != NULL ? value + 2 : -1;
}

int main(void)
{
    int context = 42;
    if (probe_subscribe(on_event, NULL) != NULL)
        return 1;

    subscription *token = probe_subscribe(on_event, &context);
    if (token == NULL || probe_dispatch(&context, 40) != 42)
        return 2;

    if (probe_unsubscribe(token) != -7 || probe_dispatch(&context, 40) != 42)
        return 3;

    if (probe_unsubscribe(token) != 0 || probe_dispatch(&context, 40) != -1)
        return 4;

    return 0;
}
