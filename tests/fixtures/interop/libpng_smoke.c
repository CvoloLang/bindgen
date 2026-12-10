#include <png.h>

int main(void)
{
    const png_byte signature[8] = { 137, 80, 78, 71, 13, 10, 26, 10 };
    const png_byte invalid[8] = { 0 };

    if (png_access_version_number() != PNG_LIBPNG_VER)
        return 1;

    if (png_sig_cmp(signature, 0, sizeof(signature)) != 0)
        return 2;

    if (png_sig_cmp(invalid, 0, sizeof(invalid)) == 0)
        return 3;

    return 0;
}
