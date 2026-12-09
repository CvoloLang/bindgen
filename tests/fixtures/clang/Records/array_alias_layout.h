/**
 * Feature: incomplete and zero-length C arrays remain unsupported inline
 * storage through typedef chains. Independent fixed arrays remain usable.
 */
typedef unsigned char tail[];
typedef tail tail_alias;
typedef unsigned char empty[0];
typedef empty empty_alias;
typedef unsigned char fixed[4];

struct flexible
{
    int count;
    tail_alias bytes;
};

struct zero
{
    int count;
    empty_alias bytes;
};

struct ordinary
{
    int count;
    fixed bytes;
};

struct pointers
{
    struct flexible* flexible;
    struct zero* zero;
    tail_alias* tail;
    empty_alias* empty;
};

void use_flexible(struct flexible* value);
void use_zero(struct zero* value);
void use_ordinary(struct ordinary* value);
void use_pointers(struct pointers* value);
void use_tail(tail_alias* value);
void use_empty(empty_alias* value);
struct flexible get_flexible(void);
struct zero get_zero(void);
