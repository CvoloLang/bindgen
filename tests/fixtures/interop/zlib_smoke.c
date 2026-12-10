/* Verify the native library independently of the generated bindings. */
#include <stdio.h>
#include <string.h>
#include <zlib.h>

int main(void)
{
    const unsigned char source[] = "123456789";
    unsigned char compressed[128];
    unsigned char decoded[9];
    const uLong source_length = sizeof(source) - 1;
    uLongf compressed_length = sizeof(compressed);
    uLongf decoded_length = 1;

    if (strcmp(zlibVersion(), ZLIB_VERSION) != 0 ||
        compressBound(source_length) > sizeof(compressed))
    {
        return 1;
    }

    if (compress2(compressed, &compressed_length, source, source_length, Z_BEST_COMPRESSION) != Z_OK ||
        compressed_length == 0 || compressed_length > sizeof(compressed))
    {
        return 2;
    }

    if (uncompress(decoded, &decoded_length, compressed, compressed_length) != Z_BUF_ERROR)
    {
        return 3;
    }

    decoded_length = sizeof(decoded);
    if (uncompress(decoded, &decoded_length, compressed, compressed_length) != Z_OK ||
        decoded_length != source_length || memcmp(decoded, source, source_length) != 0)
    {
        return 4;
    }

    if (crc32(0, decoded, (uInt)decoded_length) != 0xcbf43926UL ||
        adler32(1, decoded, (uInt)decoded_length) != 0x091e01deUL)
    {
        return 5;
    }

    printf("zlib %s native round trip passed\n", zlibVersion());
    return 0;
}
