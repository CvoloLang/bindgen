/**
 * Feature: import ordinary externally linked scalar C objects as live
 * native globals, preserve read-only declarations and inherited linkage.
 * Unsupported storage is diagnosed without inventing a scalar mapping.
 */
typedef const int read_only;
typedef unsigned long native_count;
extern const int version;
extern int counter;
extern int counter;
extern read_only alias_const;
extern native_count total;
extern double ratio;
extern unsigned char small;
int tentative;
extern int read_counter(void);
extern int read__counter;

static int hidden;
extern int hidden;
static int hidden_function(void);
extern int hidden_function(void);

extern volatile int status;
extern _Atomic int atomic_count;
extern _Thread_local int tls_count;
extern int data[4];
extern int* pointer;
extern const int* const fixed_pointer;
extern long double extended;
struct payload { int value; };
extern struct payload object;
extern int renamed __asm__("other_symbol");
