/**
 * Feature: select an explicit C API subset with complete type dependencies.
 * Unsupported declarations remain errors when requested, not silently erased.
 */
typedef enum status { STATUS_OK = 0 } status;
struct child { int value; };
typedef int (*visitor)(struct child* child);
struct item
{
    struct child* child;
    visitor visit;
};
typedef struct item item_alias;
extern status read_item(item_alias* item);
extern int selected_global;
#define SELECTED_CODE 42
#define OTHER_CODE 99
typedef int (*legacy)();
extern void use_legacy(legacy callback);
struct unrelated { int value; };
extern int unrelated_function(struct unrelated* item);
