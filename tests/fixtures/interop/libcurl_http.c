#include <curl/curl.h>
#include <string.h>

static const char expected[] = "Bindgen HTTP";

static size_t receive(char *data, size_t size, size_t count, void *context)
{
    size_t *received = context;
    size_t remaining = sizeof(expected) - 1 - *received;
    if (size != 0 && count > remaining / size)
        return 0;

    size_t length = size * count;
    if (memcmp(data, expected + *received, length) != 0)
        return 0;

    *received += length;
    return length;
}

static int check_http(CURL *handle)
{
    size_t received = 0;
    if (curl_easy_setopt(handle, CURLOPT_URL, "http://127.0.0.1:18765/bindgen") != CURLE_OK ||
        curl_easy_setopt(handle, CURLOPT_NOPROXY, "*") != CURLE_OK ||
        curl_easy_setopt(handle, CURLOPT_TIMEOUT, 5L) != CURLE_OK ||
        curl_easy_setopt(handle, CURLOPT_FAILONERROR, 1L) != CURLE_OK ||
        curl_easy_setopt(handle, CURLOPT_WRITEFUNCTION, receive) != CURLE_OK ||
        curl_easy_setopt(handle, CURLOPT_WRITEDATA, &received) != CURLE_OK)
        return 3;

    if (curl_easy_perform(handle) != CURLE_OK)
        return 4;

    return received == sizeof(expected) - 1 ? 0 : 5;
}

int main(void)
{
    if (curl_global_init(CURL_GLOBAL_DEFAULT) != CURLE_OK)
        return 1;

    CURL *handle = curl_easy_init();
    int result = 2;
    if (handle != NULL)
    {
        result = check_http(handle);
        curl_easy_cleanup(handle);
    }

    curl_global_cleanup();
    return result;
}
