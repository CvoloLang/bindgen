/**
 * Feature: named callback typedefs and callback fields preserve their C signatures.
 */
typedef int (*notify_proc)(int code, void* context);

struct callbacks
{
    int (*read)(void* context, int count);
};

void register_notify(notify_proc callback);
void register_table(struct callbacks* table);
