/**
 * Feature: callback arrays in included headers preserve their inline storage,
 * element identity, dimensions and ABI flags.
 */
typedef int (*external_entry)(int value);
typedef external_entry external_entry_alias;
typedef external_entry_alias external_entries[3];
typedef external_entries external_matrix[2];
typedef external_entry* external_slots[4];
typedef int (*external_inline_entries[2])(int value);
typedef external_entries* external_table;
typedef external_inline_entries* external_inline_table;
typedef int (*unused_entry)(double value);
typedef unused_entry unused_entries[2];
typedef int (*bad_entry)(int value, ...);
typedef bad_entry bad_entries[2];
typedef int (*bad_inline_entries[2])(int value, ...);
typedef int (*legacy_entries[2])();
