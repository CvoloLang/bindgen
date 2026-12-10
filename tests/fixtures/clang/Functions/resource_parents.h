/**
 * Feature: validate owned resource parent dependencies before native lowering.
 * Distinct opaque records must not match solely through void pointer lowering.
 */
typedef struct parent parent;
typedef struct child child;
typedef struct other other;

int open_parent(parent** result);
int close_parent(parent* value);
int open_child(parent* owner, child** result);
int close_child(child* value);

parent* create_parent(void);
void destroy_parent(parent* value);
child* create_child(parent* owner);
void destroy_child(child* value);
other* create_other(void);
void destroy_other(other* value);
