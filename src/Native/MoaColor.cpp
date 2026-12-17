#include <lcms2.h>
#include <DirectXPackedVector.h>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <array>

#define MOA extern "C" __declspec(dllexport)

// Input and output use straight alpha. Invalid profiles fall back to sRGB.
MOA int moa_icc(const uint8_t* src, int high, uint8_t* bgra, unsigned pixels,
                const uint8_t* bytes, unsigned length)
{
    if (!src || !bgra || pixels == 0 || pixels > 100000000 || !bytes || !length || length > 4194304) return 0;
    cmsHPROFILE input = cmsOpenProfileFromMem(bytes, length);
    if (!input) return 0;
    cmsHPROFILE output = cmsCreate_sRGBProfile();
    cmsHTRANSFORM transform = output && cmsGetColorSpace(input) == cmsSigRgbData ?
        cmsCreateTransform(input, high ? TYPE_RGBA_16 : TYPE_BGRA_8, output, TYPE_BGRA_8,
                           INTENT_RELATIVE_COLORIMETRIC, cmsFLAGS_COPY_ALPHA | cmsFLAGS_BLACKPOINTCOMPENSATION) : nullptr;
    if (transform) {
        cmsDoTransform(transform, src, bgra, pixels);
        cmsDeleteTransform(transform);
    }
    if (output) cmsCloseProfile(output);
    cmsCloseProfile(input);
    return transform != nullptr;
}

static float linear(float e, int transfer)
{
    if (transfer == 16) {
        // SMPTE ST 2084 inverse transfer, expressed in absolute cd/m².
        constexpr double m1 = 2610.0 / 16384, m2 = 2523.0 / 32;
        constexpr double c1 = 3424.0 / 4096, c2 = 2413.0 / 128, c3 = 2392.0 / 128;
        double x = std::pow(e, 1.0 / m2);
        return static_cast<float>(10000 * std::pow(std::max(x - c1, 0.0) / (c2 - c3 * x), 1.0 / m1));
    }
    if (transfer == 18) {
        // ITU-R BT.2100 HLG inverse OETF. Apply the reference display OOTF to luminance below.
        return e <= .5f ? e * e / 3 : (std::exp((e - .55991073f) / .17883277f) + .28466892f) / 12;
    }
    if (transfer == 8) return e;
    if (transfer == 1 || transfer == 6 || transfer == 14 || transfer == 15)
        return e < .081f ? e / 4.5f : std::pow((e + .099f) / 1.099f, 1.0f / .45f);
    return e <= .04045f ? e / 12.92f : std::pow((e + .055f) / 1.055f, 2.4f);
}

struct Rgb { float r, g, b; };
static Rgb to709(Rgb c, int primaries)
{
    if (primaries == 9) // BT.2020, D65
        return {1.660491f*c.r - .587641f*c.g - .072850f*c.b,
               -.124550f*c.r + 1.132900f*c.g - .008350f*c.b,
               -.018151f*c.r - .100579f*c.g + 1.118730f*c.b};
    if (primaries == 12) // Display P3, D65
        return {1.224940f*c.r - .224940f*c.g,
               -.042057f*c.r + 1.042057f*c.g,
               -.019638f*c.r - .078636f*c.g + 1.098274f*c.b};
    return c;
}

MOA int moa_color(const uint8_t* source, int high, uint8_t* output, unsigned pixels, int transfer,
                  int primaries, uint16_t* scRgb)
{
    if (!source || !output || pixels == 0 || pixels > 100000000) return 0;
    using DirectX::PackedVector::XMConvertFloatToHalf;
    bool hdr = transfer == 16 || transfer == 18;
    std::array<float, 65536> decode;
    const unsigned levels = high ? 65536 : 256;
    for (unsigned i = 0; i < levels; ++i) decode[i] = linear(float(i) / (levels - 1), transfer);
    static const auto srgb = [] {
        std::array<uint8_t, 65536> values{};
        for (unsigned i = 0; i < 65536; ++i) {
            float x = float(i) / 65535;
            float y = x < .0031308f ? 12.92f*x : 1.055f*std::pow(x, 1.f/2.4f) - .055f;
            values[i] = static_cast<uint8_t>(y * 255 + .5f);
        }
        return values;
    }();
    auto encode = [](float x) { return srgb[static_cast<unsigned>(std::clamp(x, 0.f, 1.f)*65535 + .5f)]; };
    for (unsigned i = 0; i < pixels; ++i, output += 4, source += high ? 8 : 4) {
        const auto p16 = reinterpret_cast<const uint16_t*>(source);
        Rgb rgb = high ? Rgb{decode[p16[0]], decode[p16[1]], decode[p16[2]]}
                       : Rgb{decode[source[2]], decode[source[1]], decode[source[0]]};
        float alpha = high ? p16[3]/65535.f : source[3]/255.f;
        rgb = to709(rgb, primaries);
        if (hdr) {
            float y = std::max(0.f, .2126f*rgb.r + .7152f*rgb.g + .0722f*rgb.b);
            float nits = transfer == 18 ? 1000.f*std::pow(y, .2f) : 1.f;
            // Windows linear scRGB uses 1.0 for 80 nits. Float preserves highlights and negative primaries.
            if (scRgb) {
                float k = nits * alpha / 80.f;
                scRgb[0] = XMConvertFloatToHalf(rgb.r*k);
                scRgb[1] = XMConvertFloatToHalf(rgb.g*k);
                scRgb[2] = XMConvertFloatToHalf(rgb.b*k);
                scRgb[3] = XMConvertFloatToHalf(alpha);
                scRgb += 4;
            }
            // SDR preview: keep linear shadows, use a continuous shoulder above half reference white.
            float x = nits * y / 203.f;
            float scale = (x > .5f ? (1.f - .25f / x) / x : 1.f) * nits / 203.f;
            rgb = {rgb.r*scale, rgb.g*scale, rgb.b*scale};
        }
        output[0] = encode(rgb.b);
        output[1] = encode(rgb.g);
        output[2] = encode(rgb.r);
        output[3] = static_cast<uint8_t>(alpha*255 + .5f);
    }
    return 1;
}
