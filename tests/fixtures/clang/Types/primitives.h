/**
 * Feature: C scalar types retain their target ABI widths in generated signatures.
 * Compiler targets: Linux x64, Windows x64, Linux x86.
 */
void no_result(void);
_Bool echo_bool(_Bool value);
char echo_char(char value);
signed char echo_signed_char(signed char value);
unsigned char echo_unsigned_char(unsigned char value);
short echo_short(short value);
unsigned short echo_unsigned_short(unsigned short value);
int echo_int(int value);
unsigned int echo_unsigned_int(unsigned int value);
long echo_long(long value);
unsigned long echo_unsigned_long(unsigned long value);
long long echo_long_long(long long value);
unsigned long long echo_unsigned_long_long(unsigned long long value);
float echo_float(float value);
double echo_double(double value);
