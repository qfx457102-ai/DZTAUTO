#include "decoder_bridge.h"
#include <atomic>
#include <memory>
#include <cstring>
#include <mutex>
#include <stdexcept>
#include <windows.h>
#include <d3d11.h>

extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
#include <libavutil/mathematics.h>
}

struct DecoderState {
    wda_frame_callback callback{};
    void* user{};
    AVCodecContext* codec{};
    AVCodecParserContext* parser{};
    AVBufferRef* hw_device{};
    AVPacket* packet{};
    AVFrame* frame{};
    std::mutex mutex;
};

static enum AVPixelFormat choose_hw_format(AVCodecContext*, const enum AVPixelFormat* formats) {
    for (auto p = formats; *p != AV_PIX_FMT_NONE; ++p) {
        if (*p == AV_PIX_FMT_D3D11) return *p;
    }
    return AV_PIX_FMT_NONE;
}

static void close_state(DecoderState* s) {
    if (!s) return;
    if (s->frame) av_frame_free(&s->frame);
    if (s->packet) av_packet_free(&s->packet);
    if (s->parser) av_parser_close(s->parser);
    if (s->codec) avcodec_free_context(&s->codec);
    if (s->hw_device) av_buffer_unref(&s->hw_device);
}

static int drain(DecoderState* s) {
    while (true) {
        const int r = avcodec_receive_frame(s->codec, s->frame);
        if (r == AVERROR(EAGAIN) || r == AVERROR_EOF) return 0;
        if (r < 0) return r;

        if (s->frame->format == AV_PIX_FMT_D3D11 && s->frame->data[0] && s->callback) {
            auto* texture = reinterpret_cast<ID3D11Texture2D*>(s->frame->data[0]);
            const int32_t slice = static_cast<int32_t>(reinterpret_cast<intptr_t>(s->frame->data[1]));
            texture->AddRef(); // ownership is transferred to managed D3D11VideoFrame lease
            int64_t pts100ns = 0;
            if (s->frame->best_effort_timestamp != AV_NOPTS_VALUE && s->codec->time_base.den > 0) {
                pts100ns = av_rescale_q(s->frame->best_effort_timestamp, s->codec->time_base, AVRational{1, 10000000});
            }
            s->callback(s->user, texture, slice, s->frame->width, s->frame->height, pts100ns);
        }
        av_frame_unref(s->frame);
    }
}

extern "C" WDA_API void* wda_decoder_create(wda_frame_callback callback, void* user) {
    try {
        auto s = std::make_unique<DecoderState>();
        s->callback = callback;
        s->user = user;

        const AVCodec* decoder = avcodec_find_decoder(AV_CODEC_ID_H264);
        if (!decoder) return nullptr;
        s->codec = avcodec_alloc_context3(decoder);
        s->parser = av_parser_init(AV_CODEC_ID_H264);
        s->packet = av_packet_alloc();
        s->frame = av_frame_alloc();
        if (!s->codec || !s->parser || !s->packet || !s->frame) { close_state(s.get()); return nullptr; }

        if (av_hwdevice_ctx_create(&s->hw_device, AV_HWDEVICE_TYPE_D3D11VA, nullptr, nullptr, 0) < 0) {
            close_state(s.get()); return nullptr;
        }
        s->codec->hw_device_ctx = av_buffer_ref(s->hw_device);
        s->codec->get_format = choose_hw_format;
        s->codec->flags |= AV_CODEC_FLAG_LOW_DELAY;
        s->codec->thread_count = 1; // hardware decoder handles parallelism; avoids excess per-device CPU threads
        if (avcodec_open2(s->codec, decoder, nullptr) < 0) { close_state(s.get()); return nullptr; }
        return s.release();
    } catch (...) { return nullptr; }
}

extern "C" WDA_API int32_t wda_decoder_push(void* opaque, const uint8_t* data, int32_t size) {
    if (!opaque || !data || size <= 0) return AVERROR(EINVAL);
    auto* s = static_cast<DecoderState*>(opaque);
    std::lock_guard<std::mutex> guard(s->mutex);

    const uint8_t* cursor = data;
    int remaining = size;
    while (remaining > 0) {
        uint8_t* parsed = nullptr;
        int parsed_size = 0;
        const int consumed = av_parser_parse2(s->parser, s->codec, &parsed, &parsed_size,
            cursor, remaining, AV_NOPTS_VALUE, AV_NOPTS_VALUE, 0);
        if (consumed < 0) return consumed;
        if (consumed == 0 && parsed_size == 0) return AVERROR_INVALIDDATA;
        cursor += consumed;
        remaining -= consumed;
        if (parsed_size <= 0) continue;

        av_packet_unref(s->packet);
        if (av_new_packet(s->packet, parsed_size) < 0) return AVERROR(ENOMEM);
        memcpy(s->packet->data, parsed, parsed_size);
        int r = avcodec_send_packet(s->codec, s->packet);
        if (r == AVERROR(EAGAIN)) {
            r = drain(s);
            if (r < 0) return r;
            r = avcodec_send_packet(s->codec, s->packet);
        }
        if (r < 0) return r;
        r = drain(s);
        if (r < 0) return r;
    }
    return 0;
}

extern "C" WDA_API void wda_decoder_flush(void* opaque) {
    if (!opaque) return;
    auto* s = static_cast<DecoderState*>(opaque);
    std::lock_guard<std::mutex> guard(s->mutex);
    avcodec_flush_buffers(s->codec);
    if (s->parser) { av_parser_close(s->parser); s->parser = av_parser_init(AV_CODEC_ID_H264); }
}

extern "C" WDA_API void wda_decoder_destroy(void* opaque) {
    auto* s = static_cast<DecoderState*>(opaque);
    if (!s) return;
    { std::lock_guard<std::mutex> guard(s->mutex); close_state(s); }
    delete s;
}

extern "C" WDA_API void wda_d3d11_texture_release(void* texture) {
    if (texture) reinterpret_cast<ID3D11Texture2D*>(texture)->Release();
}
