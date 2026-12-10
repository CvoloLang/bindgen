#include "native.h"
#include <stdarg.h>

int probe_check(int scenario, ...)
{
    va_list arguments;
    va_start(arguments, scenario);

    int valid = 0;
    switch (scenario)
    {
        case 0:
            valid = 1;
            break;
        case 1:
            valid = va_arg(arguments, int) == -42;
            break;
        case 2:
        {
            const int *value = va_arg(arguments, const int *);
            valid = value != 0 && *value == 42;
            break;
        }
        case 3:
            valid = va_arg(arguments, double) == 2.5;
            break;
        case 4:
        {
            int first = va_arg(arguments, int);
            double second = va_arg(arguments, double);
            const int *third = va_arg(arguments, const int *);
            long fourth = va_arg(arguments, long);
            double fifth = va_arg(arguments, double);
            valid = first == 17 && second == 1.25 && third != 0 &&
                *third == 42 && fourth == 4294967297L && fifth == -0.5;
            break;
        }
        case 5:
        {
            int narrow = va_arg(arguments, int);
            double real = va_arg(arguments, double);
            valid = narrow == 250 && real == 3.5;
            break;
        }
        case 6:
            valid = va_arg(arguments, int) == -123;
            break;
        case 7:
            valid = va_arg(arguments, double) == 3.5;
            break;
        case 8:
            valid = va_arg(arguments, int) == 60000;
            break;
        case 9:
            valid = va_arg(arguments, int) == 250;
            break;
    }

    va_end(arguments);
    return valid;
}
