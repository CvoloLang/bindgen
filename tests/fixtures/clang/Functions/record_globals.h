/**
 * Feature: import native structure globals only with verified storage
 * layout, independently of the function aggregate calling classification.
 * Compiler Target: verified Linux x64 integer storage subset.
 */
struct pair { int first; int second; };
typedef struct pair pair_alias;
struct twelve { int a; int b; int c; };
struct padded { unsigned char flag; long value; };
struct float_payload { float value; };
struct qualified { const int value; };
struct volatile_member { volatile int value; };
struct packed { char flag; int value; } __attribute__((packed));
struct incomplete;
union overlap { int a; unsigned int b; };

extern struct pair live;
extern const pair_alias readonly_pair;
extern struct twelve three;
extern struct padded with_padding;
extern struct float_payload floating;
extern struct qualified const_member;
extern struct volatile_member volatile_field;
extern struct packed unaligned;
extern struct incomplete unknown;
extern union overlap ambiguous;
struct twelve by_value(struct twelve value);
