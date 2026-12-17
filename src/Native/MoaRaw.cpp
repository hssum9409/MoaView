// The host pins a read-only input buffer until Close. Every object lives in
// the restricted photo decoder process. No path is passed to a RAW codec.
#include <libraw/libraw.h>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <memory>
#include <omp.h>
#include <cstring>
#include <vector>

bool expandGoPro(uint8_t*, size_t, std::vector<uint8_t>&);

#define API extern "C" __declspec(dllexport)
namespace {
constexpr uint64_t maxInput = 512ull << 20;
constexpr uint64_t maxPixels = 100000000;
struct Description {
    int width, height, flip, bits;
    float iso, aperture, shutter, focal;
    int64_t timestamp;
    char camera[160];
};
static_assert(sizeof(Description) == 200);
bool valid(int w, int h) {
    return w > 0 && h > 0 && w <= 64000 && h <= 64000 &&
        static_cast<uint64_t>(w) * h <= maxPixels;
}
struct Decoder {
    uint8_t* input = nullptr;
    size_t length = 0;
    std::vector<uint8_t> dng;
    LibRaw raw;
    int width = 0, height = 0, channels = 0;
    bool rendered = false;
    bool sensor = false;
};
}

API Decoder* MoaRaw_Open(void* input, uint64_t length, Description* result) noexcept {
    if (!input || length < 8 || length > maxInput || !result) return nullptr;
    try {
        // Multiple panes can decode concurrently. Bound per-worker threads and scratch buffers.
        omp_set_num_threads(std::min(4, omp_get_num_procs()));
        auto owner = std::make_unique<Decoder>();
        auto& raw = owner->raw;
        auto& data = raw.imgdata;
        data.rawparams.max_raw_memory_mb = 1152;
        if (raw.open_buffer(input, static_cast<size_t>(length)) != LIBRAW_SUCCESS || !data.idata.raw_count)
            return nullptr;
        if (data.idata.dng_version && data.idata.maker_index == LIBRAW_CAMERAMAKER_GoPro) {
            owner->input = static_cast<uint8_t*>(input);
            owner->length = length;
        }
        *result = {};
        int channels = 0, depth = 0;
        raw.get_mem_image_format(&result->width, &result->height, &channels, &depth);
        if (result->width <= 0 || result->height <= 0) return nullptr;
        result->flip = data.sizes.flip & 7;
        if (data.color.raw_bps > 0 && data.color.raw_bps <= 32)
            result->bits = static_cast<int>(data.color.raw_bps);
        else
            for (auto value = data.color.maximum; value; value >>= 1) ++result->bits;
        result->iso = data.other.iso_speed;
        result->aperture = data.other.aperture;
        result->shutter = data.other.shutter;
        result->focal = data.other.focal_len;
        result->timestamp = data.other.timestamp;
        const char* make = data.idata.normalized_make[0] ? data.idata.normalized_make : data.idata.make;
        const char* model = data.idata.normalized_model[0] ? data.idata.normalized_model : data.idata.model;
        std::snprintf(result->camera, sizeof(result->camera), "%.63s %.63s", make, model);
        return owner.release();
    } catch (...) { return nullptr; }
}

// ARRIRAW and Light supply already unpacked samples. They do not carry
// a calibration matrix we can use here. Keep the output explicitly uncalibrated.
API Decoder* MoaRaw_OpenBayer(const unsigned char* buffer, int width, int height,
        int pattern, int bits, int black) noexcept {
    if (!buffer || !valid(width, height) || width < 32 || height < 32 ||
        (bits != 10 && bits != 12 && bits != 14) || black < 0 || black >= (1 << bits) ||
        (pattern != 0x94 && pattern != 0x61 && pattern != 0x49 && pattern != 0x16)) return nullptr;
    try {
        omp_set_num_threads(std::min(4, omp_get_num_procs()));
        auto owner = std::make_unique<Decoder>();
        owner->sensor = true;
        auto& raw = owner->raw;
        raw.imgdata.rawparams.max_raw_memory_mb = 1152;
        if (raw.open_bayer(buffer, width * height * 2, static_cast<ushort>(width),
            static_cast<ushort>(height), 0, 0, 0, 0, 0, static_cast<unsigned char>(pattern),
            0, (16 - bits) << 4, black) != LIBRAW_SUCCESS) return nullptr;
        return owner.release();
    } catch (...) { return nullptr; }
}

// A borrowed JPEG, RGB bitmap or grayscale preview. The next operation can
// invalidate the returned bytes. Do not expose any file offset to the parent.
API const void* MoaRaw_Preview(Decoder* owner, int edge, int* size, int* width, int* height, int* type) noexcept {
    if (!owner || !size || !width || !height || !type || edge <= 0) return nullptr;
    try {
        auto& raw = owner->raw;
        auto& list = raw.imgdata.thumbs_list;
        int candidate = -1, best = 0;
        for (int j = 0; j < std::min(list.thumbcount, LIBRAW_THUMBNAIL_MAXCOUNT); ++j) {
            const auto &item = list.thumblist[j];
            int span = std::max(item.twidth, item.theight);
            if (!valid(item.twidth, item.theight) || item.tformat != LIBRAW_INTERNAL_THUMBNAIL_JPEG ||
                !item.tlength || item.tlength > (64u << 20) || span < edge) continue;
            if (!best || span < best) { best = span; candidate = j; }
        }
        int status = candidate < 0 ? raw.unpack_thumb() : raw.unpack_thumb_ex(candidate);
        const auto& thumb = raw.imgdata.thumbnail;
        if (status != LIBRAW_SUCCESS || !thumb.thumb || thumb.tlength < 8 || thumb.tlength > (64u << 20)) return nullptr;
        if (thumb.tformat == LIBRAW_THUMBNAIL_JPEG) *type = 0;
        else if (thumb.tformat == LIBRAW_THUMBNAIL_BITMAP && (thumb.tcolors == 1 || thumb.tcolors == 3) &&
            valid(thumb.twidth, thumb.theight) && thumb.tlength == static_cast<unsigned>(thumb.twidth) * thumb.theight * thumb.tcolors)
            *type = thumb.tcolors;
        else return nullptr;
        *size = static_cast<int>(thumb.tlength);
        *width = thumb.twidth;
        *height = thumb.theight;
        return thumb.thumb;
    } catch (...) { return nullptr; }
}

API int MoaRaw_Develop(Decoder* owner, int half, int* width, int* height) noexcept {
    if (!owner || !width || !height || owner->rendered) return 0;
    try {
        auto& raw = owner->raw;
        auto& data = raw.imgdata;
        if (owner->input && expandGoPro(owner->input, owner->length, owner->dng)) {
            raw.recycle();
            data.rawparams.max_raw_memory_mb = 1152;
            if (raw.open_buffer(owner->dng.data(), owner->dng.size()) != LIBRAW_SUCCESS) return 0;
        }
        auto& out = data.params;
        if (!valid(data.sizes.width, data.sizes.height) && !half) return 0;
        out.use_camera_wb = !owner->sensor;
        out.use_auto_wb = owner->sensor;
        out.output_color = owner->sensor ? 0 : 1; // Use sRGB primaries when the camera matrix is known.
        out.gamm[0] = 1.0 / 2.4;
        out.gamm[1] = 12.92;
        out.output_bps = 8;
        out.half_size = half != 0;
        if (raw.unpack() != LIBRAW_SUCCESS || raw.dcraw_process() != LIBRAW_SUCCESS) return 0;
        int depth = 0;
        raw.get_mem_image_format(&owner->width, &owner->height, &owner->channels, &depth);
        if (!valid(owner->width, owner->height) || (owner->channels != 3 && owner->channels != 1) || depth != 8) return 0;
        *width = owner->width;
        *height = owner->height;
        owner->rendered = true;
        return 1;
    } catch (...) { return 0; }
}

// Expand each row from the right, so no second full-sized RGB buffer is needed.
API int MoaRaw_Copy(Decoder* owner, unsigned char* dst, int capacity) noexcept {
    if (!owner || !owner->rendered || !dst || capacity < owner->width * owner->height * 4) return 0;
    try {
        const int stride = owner->width * 4, n = owner->channels;
        if (owner->raw.copy_mem_image(dst, stride, 1) != LIBRAW_SUCCESS) return 0;
        for (int y = 0; y < owner->height; ++y) {
            auto line = dst + stride * y;
            for (int x = owner->width - 1; x >= 0; --x) {
                auto src = line + x * n;
                const auto b = src[0], g = src[n == 3 ? 1 : 0], r = src[n - 1];
                auto pixel = line + x * 4;
                pixel[0] = b; pixel[1] = g; pixel[2] = r; pixel[3] = 255;
            }
        }
        return 1;
    } catch (...) { return 0; }
}
API void MoaRaw_Close(Decoder* owner) noexcept { delete owner; }
