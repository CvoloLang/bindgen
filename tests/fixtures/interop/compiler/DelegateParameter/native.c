typedef int (*transform)(int value);

static int apply(transform callback, void* context)
{
    return callback(*(int*)context);
}

void* GetApply(void)
{
    return (void*)apply;
}
