#include <curl/curl.h>
#include <string.h>

static int check_round_trip(CURL *handle)
{
    const char input[] = "a b+c/%";
    const char expected[] = "a%20b%2Bc%2F%25";
    char *encoded = curl_easy_escape(handle, input, (int)(sizeof(input) - 1));
    if (encoded == NULL)
        return 3;

    int result = 0;
    if (strcmp(encoded, expected) != 0)
        result = 4;
    else
    {
        int length = 0;
        char *decoded = curl_easy_unescape(handle, encoded, 0, &length);
        if (decoded == NULL)
            result = 5;
        else
        {
            if (length != (int)(sizeof(input) - 1) || memcmp(decoded, input, sizeof(input)) != 0)
                result = 6;
            curl_free(decoded);
        }
    }

    curl_free(encoded);
    return result;
}

int main(void)
{
    if (strncmp(curl_version(), "libcurl/8.12.1", 14) != 0)
        return 1;

    if (curl_global_init(CURL_GLOBAL_DEFAULT) != CURLE_OK)
        return 2;

    CURL *handle = curl_easy_init();
    int result = 7;
    if (handle != NULL)
    {
        result = check_round_trip(handle);
        curl_easy_cleanup(handle);
    }

    curl_global_cleanup();
    return result;
}
