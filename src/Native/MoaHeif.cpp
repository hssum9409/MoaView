// The compressed memory belongs to the managed decoder until moa_heif_close.
#include <libheif/heif.h>
#include <algorithm>
#include <cstdint>
#include <memory>
#include <new>

#define MOA extern "C" __declspec(dllexport)
struct HeifHeader { int width, height, depth, primaries, transfer, iccSize; };

struct Source {
    heif_context* context = nullptr;
    heif_image_handle* image = nullptr;
    ~Source() {
        if (image) heif_image_handle_release(image);
        if (context) heif_context_free(context);
        heif_deinit();
    }
};

MOA void moa_heif_close(Source* source) { delete source; }

// Keep allocation failures inside the native boundary. The managed worker treats
// a null handle or a failed read as a decode error and can open the next photo.
MOA Source* moa_heif_open(const uint8_t* data, size_t size, HeifHeader* header) noexcept try
{
    if (!data || !header || !size || heif_init(nullptr).code != heif_error_Ok) return nullptr;
    std::unique_ptr<Source> s(new (std::nothrow) Source());
    if (!s) { heif_deinit(); return nullptr; }
    s->context = heif_context_alloc();
    if (!s->context) return nullptr;
    heif_context_set_max_decoding_threads(s->context, 4);
    auto limits = heif_context_get_security_limits(s->context);
    if (limits) {
        limits->max_image_size_pixels = 100000000;
        limits->max_number_of_tiles = 4096;
        limits->max_color_profile_size = 4194304;
        limits->max_items = 8192;
        limits->max_total_memory = 1024ull * 1024 * 1024;
    }
    if (heif_context_read_from_memory_without_copy(s->context, data, size, nullptr).code != heif_error_Ok ||
        heif_context_get_primary_image_handle(s->context, &s->image).code != heif_error_Ok || !s->image)
        return nullptr;
    auto handle = s->image;
    header->width = heif_image_handle_get_width(handle);
    header->height = heif_image_handle_get_height(handle);
    header->depth = heif_image_handle_get_luma_bits_per_pixel(handle);
    if (header->depth < 1) header->depth = 8;
    header->transfer = header->primaries = 2;
    heif_color_profile_nclx* profile = nullptr;
    if (heif_image_handle_get_nclx_color_profile(handle, &profile).code == heif_error_Ok && profile) {
        header->primaries = profile->color_primaries;
        header->transfer = profile->transfer_characteristics;
    }
    if (profile) heif_nclx_color_profile_free(profile);
    auto bytes = heif_image_handle_get_raw_color_profile_size(handle);
    header->iccSize = bytes <= 4194304 ? static_cast<int>(bytes) : 0;
    return s.release();
}
catch (...) { return nullptr; }

MOA int moa_heif_profile(Source* s, uint8_t* profile, size_t size) noexcept try
{
    return s && profile && size && size == heif_image_handle_get_raw_color_profile_size(s->image) &&
        heif_image_handle_get_raw_color_profile(s->image, profile).code == heif_error_Ok;
}
catch (...) { return 0; }

static uint16_t straight(unsigned sample, unsigned alpha, unsigned maxValue, bool premultiplied)
{
    if (!alpha && premultiplied) return 0;
    unsigned divisor = premultiplied ? alpha : maxValue;
    return static_cast<uint16_t>((std::min(sample, divisor) * 65535u + divisor / 2) / divisor);
}

MOA int moa_heif_read(Source* s, uint8_t* dst, int width, int height, size_t capacity, int high) noexcept try
{
    size_t pixelSize = high ? 8 : 4;
    if (!s || !dst || width < 1 || height < 1 || width > 64000 || height > 64000 ||
        uint64_t(width) * height * pixelSize > capacity) return 0;
    std::unique_ptr<heif_decoding_options, decltype(&heif_decoding_options_free)> options(
        heif_decoding_options_alloc(), heif_decoding_options_free);
    if (!options) return 0;
    options->strict_decoding = 1;
    options->convert_hdr_to_8bit = !high;
    heif_image* image = nullptr;
    auto chroma = high ? heif_chroma_interleaved_RRGGBBAA_LE : heif_chroma_interleaved_RGBA;
    auto error = heif_decode_image(s->image, &image, heif_colorspace_RGB, chroma, options.get());
    std::unique_ptr<heif_image, decltype(&heif_image_release)> decoded(image, heif_image_release);
    if (error.code != heif_error_Ok || !image) return 0;
    const auto channel = heif_channel_interleaved;
    size_t stride = 0;
    auto plane = heif_image_get_plane_readonly2(image, channel, &stride);
    int bits = heif_image_get_bits_per_pixel_range(image, channel);
    if (!plane || heif_image_get_chroma_format(image) != chroma ||
        heif_image_get_width(image, channel) != width || heif_image_get_height(image, channel) != height ||
        stride < size_t(width) * pixelSize || bits < 1 || bits > 16 || (!high && bits != 8))
        return 0;
    bool premultiplied = heif_image_is_premultiplied_alpha(image) != 0;
    unsigned maxValue = (1u << bits) - 1;
    for (int y = 0; y < height; ++y) {
        auto line = plane + y * stride;
        auto out = dst + size_t(y) * width * pixelSize;
        if (high) {
            auto p = reinterpret_cast<const uint16_t*>(line);
            auto q = reinterpret_cast<uint16_t*>(out);
            for (int x = 0; x < width; ++x, p += 4, q += 4) {
                for (int c = 0; c < 3; ++c) q[c] = straight(p[c], p[3], maxValue, premultiplied);
                q[3] = straight(p[3], 0, maxValue, false);
            }
        } else {
            for (int x = 0; x < width; ++x, line += 4, out += 4) {
                for (int c = 0; c < 3; ++c)
                    out[2 - c] = premultiplied ? static_cast<uint8_t>(straight(line[c], line[3], 255, true) / 257) : line[c];
                out[3] = line[3];
            }
        }
    }
    return 1;
}
catch (...) { return 0; }
