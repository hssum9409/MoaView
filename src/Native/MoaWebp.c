// Compile only the decoder/demux parts of libwebp. Keep ABI-specific structs in C.
#include <webp/demux.h>
#include <stdint.h>

#define MOA __declspec(dllexport)

MOA WebPAnimDecoder *moa_webp_open(const uint8_t *data, size_t length, uint32_t info[4])
{
    WebPData source = {data, length};
    WebPAnimDecoderOptions options;
    int w, h;
    if (!WebPGetInfo(data,length,&w,&h) || w<=0 || h<=0 || (uint64_t)w*h > 100000000 ||
        !WebPAnimDecoderOptionsInit(&options)) return NULL;
    options.color_mode=MODE_BGRA;
    options.use_threads=1;
    WebPAnimDecoder *d=WebPAnimDecoderNew(&source,&options);
    if (!d) return NULL;
    WebPAnimInfo header;
    if (!WebPAnimDecoderGetInfo(d,&header) || header.canvas_width!=(uint32_t)w ||
        header.canvas_height!=(uint32_t)h || !header.frame_count || header.frame_count>12000) {
        WebPAnimDecoderDelete(d);
        return NULL;
    }
    info[0]=header.canvas_width;
    info[1]=header.canvas_height;
    info[2]=header.frame_count;
    info[3]=header.loop_count;
    return d;
}

MOA int moa_webp_next(WebPAnimDecoder *d, uint8_t **pixels, int *timestamp)
{
    return WebPAnimDecoderGetNext(d,pixels,timestamp);
}
MOA void moa_webp_reset(WebPAnimDecoder *d) { WebPAnimDecoderReset(d); }
MOA void moa_webp_close(WebPAnimDecoder *d) { WebPAnimDecoderDelete(d); }
