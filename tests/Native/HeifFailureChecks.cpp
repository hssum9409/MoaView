// Exercise the C ABI with deterministic allocation failures. Only this test
// translation unit intercepts calls. The DLL used by the app has no test hooks.
#include <libheif/heif.h>
#include <cstdio>
#include <fstream>
#include <iterator>
#include <new>
#include <vector>

static bool failProfile, failPlane;
static int contexts, handles, freedOptions, images, shutdowns;

static void freeOptions(heif_decoding_options* p) { ++freedOptions; heif_decoding_options_free(p); }
static void freeImage(heif_image* p) { ++images; heif_image_release(p); }
#define heif_context_free(p) (++contexts, heif_context_free(p))
#define heif_image_handle_release(p) (++handles, heif_image_handle_release(p))
#define heif_deinit() (++shutdowns, heif_deinit())
#define heif_decoding_options_free freeOptions
#define heif_image_release freeImage
#define heif_image_handle_get_raw_color_profile_size(p) \
    (failProfile ? throw std::bad_alloc() : heif_image_handle_get_raw_color_profile_size(p))
#define heif_image_get_plane_readonly2(...) \
    (failPlane ? throw std::bad_alloc() : heif_image_get_plane_readonly2(__VA_ARGS__))
#include "../../src/Native/MoaHeif.cpp"

int main()
{
    std::ifstream file(".tools/libheif-1.23.7/examples/example.heic", std::ios::binary);
    std::vector<uint8_t> bytes(std::istreambuf_iterator<char>{file}, {});
    if (bytes.empty()) return 1;
    HeifHeader header{};
    auto open = [&] { return moa_heif_open(bytes.data(), bytes.size(), &header); };
    failProfile = true;
    if (open() || contexts != 1 || handles != 1 || shutdowns != 1) return 2;
    failProfile = false;
    auto source = open();
    if (!source || header.width != 1280 || header.height != 854) return 3;
    std::vector<uint8_t> pixels(size_t(header.width) * header.height * 4);
    auto read = [&] {
        return moa_heif_read(source, pixels.data(), header.width, header.height, pixels.size(), 0);
    };
    failPlane = true;
    if (read() || freedOptions != 1 || images != 1) return 4;
    failPlane = false;
    if (!read() || pixels[3] != 255 || freedOptions != 2 || images != 2) return 5;
    moa_heif_close(source);
    if (contexts != 2 || handles != 2 || shutdowns != 2) return 6;
    std::puts("PASS  HEIC allocation failures, resource release, reopen and retry");
    return 0;
}
