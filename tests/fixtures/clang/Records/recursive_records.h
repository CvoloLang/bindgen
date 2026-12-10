/**
 * Feature: recursive C records retain their complete definitions and typed
 * pointer edges. Forward declarations do not make a complete record opaque.
 * Mutually recursive emitted types may require Cvolo forward resolution.
 */
typedef struct node node;

struct node
{
    int value;
    node* next;
};

struct parent;
struct child
{
    struct parent* owner;
};

struct parent
{
    struct child* first;
};

struct incomplete;

struct handle
{
    struct incomplete* context;
};

void use_node(node* value);
void use_parent(struct parent* value);
void use_handle(struct handle* value);

struct visitor_node;
typedef int (*visit_proc)(struct visitor_node* value);

struct visitor_node
{
    visit_proc visit;
};

void use_visitor(struct visitor_node* value);
