#include <cstdint>
#include <cstring>
#include <vector>

extern "C" int MoaVc5Decode(void*, size_t, int, int, void*, size_t);

namespace {
uint32_t little(const uint8_t* p) {
    uint32_t value;
    std::memcpy(&value, p, sizeof(value));
    return value;
}
unsigned be16(const uint8_t* p) { return (p[0] << 8) | p[1]; }
}

// The GoPro cameras store one VC-5 tile in the first little-endian DNG IFD.
// Keep all camera metadata and the original file intact. LibRaw sees a private,
// uncompressed version of the same DNG only when development is requested.
bool expandGoPro(uint8_t* data, size_t length, std::vector<uint8_t>& dng) {
    if (length < 16 || std::memcmp(data, "II*\0", 4)) return false;
    size_t start = little(data + 4);
    if (start < 8 || start > length - 4) return false;
    const size_t entries = little(data + start) & 65535;
    if (entries > 1024 || entries > (length - start - 2) / 12) return false;
    size_t compression = 0, offsets = 0, counts = 0;
    unsigned width = 0, height = 0, pattern = 0, white = 0, bits = 0, photo = 0;
    for (size_t i = 0; i < entries; ++i) {
        const auto pos = start + 2 + 12 * i;
        const auto tagType = little(data + pos), count = little(data + pos + 4);
        const auto tag = tagType & 65535, type = tagType >> 16;
        const auto value = little(data + pos + 8);
        if (tag == 33422 && type == 1 && count == 4) pattern = value;
        if (count != 1 || (type != 3 && type != 4)) continue;
        const auto scalar = type == 3 ? value & 65535 : value;
        switch (tag) {
        case 256: width = scalar; break;
        case 257: height = scalar; break;
        case 258: bits = scalar; break;
        case 259: if (scalar == 9) compression = pos + 8; break;
        case 262: photo = scalar; break;
        case 324: if (type == 4) offsets = pos + 8; break;
        case 325: if (type == 4) counts = pos + 8; break;
        case 50717: white = scalar; break;
        }
    }
    if (!compression || !offsets || !counts || bits != 16 || photo != 32803 ||
        (pattern != 0x02010100 && pattern != 0x01000201) ||
        (white != 4095 && white != 16383) || width < 32 || height < 32 ||
        width > 16384 || height > 16384 || width * height > 100000000) return false;
    size_t offset = little(data + offsets), size = little(data + counts);
    if (size < 64 || offset > length || size > length - offset) return false;
    auto bytes = data + offset;
    if (std::memcmp(bytes, "VC-5", 4) || be16(bytes + 4) != 12 || be16(bytes + 6) != 4 ||
        be16(bytes + 8) != 20 || be16(bytes + 10) != width ||
        be16(bytes + 12) != 21 || be16(bytes + 14) != height) return false;

    uint32_t rawOffset = static_cast<uint32_t>((length + 3) & ~size_t(3));
    uint32_t rawSize = width * height * 2;
    dng.resize(size_t(rawOffset) + rawSize);
    if (!MoaVc5Decode(bytes, size, pattern == 0x01000201, white == 4095 ? 12 : 14,
        dng.data() + rawOffset, rawSize)) return false;
    std::memcpy(dng.data(), data, length);
    uint32_t plain = 1;
    std::memcpy(dng.data() + compression, &plain, 4);
    std::memcpy(dng.data() + offsets, &rawOffset, 4);
    std::memcpy(dng.data() + counts, &rawSize, 4);
    return true;
}
