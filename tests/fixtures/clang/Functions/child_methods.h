/**
 * Feature: child acquisition methods use explicit parent positions and
 * forward existing typed results, including output slots before the receiver.
 */
typedef struct parent parent;
typedef struct child child;

parent* create_parent(void);
void destroy_parent(parent* value);
child* create_child(int flags, parent* owner);
void destroy_child(child* value);
int open_child(child** result, int flags, parent* owner, const char* text);
int close_child(child* value);
child* address(parent* owner);
child* unlinked_child(parent* owner);
int open_child_typed(void);
