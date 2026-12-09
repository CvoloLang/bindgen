/**
 * Feature: public scalar typedef chains preserve the native names and alias targets.
 */
typedef unsigned int item_id;
typedef item_id item_alias;
item_alias next_item(item_id value);
