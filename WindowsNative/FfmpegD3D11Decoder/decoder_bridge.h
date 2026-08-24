#pragma once
#include <stdint.h>
#ifdef _WIN32
#define WDA_API __declspec(dllexport)
#else
#define WDA_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef void(__stdcall *wda_frame_callback)(void* user,
    void* d3d11_texture,
    int32_t array_slice,
    int32_t width,
    int32_t height,
    int64_t pts_100ns);

WDA_API void* wda_decoder_create(wda_frame_callback callback, void* user);
WDA_API int32_t wda_decoder_push(void* decoder, const uint8_t* data, int32_t size);
WDA_API void wda_decoder_flush(void* decoder);
WDA_API void wda_decoder_destroy(void* decoder);
WDA_API void wda_d3d11_texture_release(void* texture);

#ifdef __cplusplus
}
#endif
