#include <png.h>
#include <string.h>

int main(void)
{
    const unsigned char encoded[] = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0, 31, 21, 196, 137, 0, 0, 0, 16, 73, 68, 65, 84, 120, 1, 1, 5, 0, 250, 255, 0, 65, 66, 67, 255, 3, 84, 1, 198, 114, 163, 1, 110, 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 };
    const unsigned char expected[] = { 65, 66, 67, 255 };
    unsigned char pixels[4] = { 0 };
    png_image image = { 0 };
    image.version = PNG_IMAGE_VERSION;

    if (!png_image_begin_read_from_memory(&image, encoded, sizeof(encoded)))
    {
        png_image_free(&image);
        return 1;
    }

    if (image.width != 1 || image.height != 1)
    {
        png_image_free(&image);
        return 2;
    }

    image.format = PNG_FORMAT_RGBA;
    int valid = png_image_finish_read(&image, NULL, pixels, 0, NULL) &&
        memcmp(pixels, expected, sizeof(expected)) == 0;
    png_image_free(&image);
    return valid ? 0 : 3;
}
