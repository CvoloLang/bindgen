/**
 * Feature: link generated native bindings to a static archive whose public
 * functions reference a global and helper in a separate archive member.
 */
#ifndef BINDGEN_STATIC_ARCHIVE_H
#define BINDGEN_STATIC_ARCHIVE_H

typedef int (*archive_transform)(int);
extern int archive_counter;
int archive_add(int value);
int archive_apply(archive_transform transform, int value);

#endif
