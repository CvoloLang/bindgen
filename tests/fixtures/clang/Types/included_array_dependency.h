/**
 * Feature: included C arrays retain inline extents and the const
 * qualification of an array target when addressed through a typedef.
 */
typedef unsigned long included_words[4];
typedef included_words words_alias;
typedef included_words included_grid[2];
typedef const int included_readonly[3];
typedef const included_words included_fixed_words;
typedef included_fixed_words* included_fixed_row;
typedef included_words* included_row;
typedef included_row included_rows[2];
typedef int* included_slots[5];

typedef unsigned char included_tail[];
typedef unsigned char included_zero[0];
typedef int included_aligned_array[4] __attribute__((aligned(32)));
typedef int included_unused_array[8];
int dependency_function(void);
