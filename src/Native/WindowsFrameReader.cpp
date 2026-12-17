// One local file, one bounded request. No URL resolver or bundled audio/video codecs.
// The host attaches its job object before writing the first byte to stdin.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <fcntl.h>
#include <io.h>
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

namespace {
using Microsoft::WRL::ComPtr;
using Picture = ComPtr<IMFSample>;
constexpr DWORD video = static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
constexpr int64_t maxTime = 864000000000LL;
constexpr int thumbWidth = 64, thumbHeight = 36;
using Thumbnail = std::array<uint8_t, thumbWidth * thumbHeight * 4>;
struct Request { int64_t anchor; int32_t delta, flags; };
struct Result { int64_t time; int32_t width, height, sarNum, sarDen; };
static_assert(sizeof(Request) == 16 && sizeof(Result) == 24);

void require(HRESULT status) {
    if (FAILED(status)) throw status;
}

struct Rows {
    ComPtr<IMFMediaBuffer> storage;
    ComPtr<IMF2DBuffer2> plane;
    BYTE* top = nullptr;
    LONG stride = 0;

    Rows(IMFSample* sample, int w, int h, int defaultStride) {
        require(sample->ConvertToContiguousBuffer(&storage));
        BYTE* base = nullptr;
        DWORD length = 0;
        if (SUCCEEDED(storage.As(&plane))) {
            require(plane->Lock2DSize(MF2DBuffer_LockFlags_Read, &top, &stride, &base, &length));
        } else {
            require(storage->Lock(&base, nullptr, &length));
            stride = defaultStride;
            top = base;
        }
        const auto delta = static_cast<int64_t>(stride) * (h - 1);
        if (!plane && delta < 0 && -delta < length) top -= delta;
        const auto offset = static_cast<int64_t>(reinterpret_cast<uintptr_t>(top)) -
            static_cast<int64_t>(reinterpret_cast<uintptr_t>(base));
        if (!base || !top || std::abs(int64_t(stride)) < w * 4 ||
            offset + std::min<int64_t>(0, delta) < 0 ||
            offset + std::max<int64_t>(0, delta) + w * 4 > length) {
            unlock();
            throw E_INVALIDARG;
        }
    }
    Rows(const Rows&) = delete;
    void unlock() { if (plane) plane->Unlock2D(); else storage->Unlock(); }
    ~Rows() { unlock(); }
    const BYTE* row(int y) const { return top + int64_t(y) * stride; }
};

struct Reader {
    ComPtr<IMFSourceReader> reader;
    int width = 0, height = 0, storageHeight = 0, stride = 0, rotation = 0;
    UINT32 sarNum = 1, sarDen = 1;
    int64_t nominal = 40000, origin = -1;
    bool eof = false;

    void open(const wchar_t* path, bool rotate) {
        if (wcslen(path) < 3 || !iswalpha(path[0]) || path[1] != L':' ||
            (path[2] != L'\\' && path[2] != L'/') || wcschr(path + 2, L':')) throw E_INVALIDARG;
        wchar_t drive[] = {path[0], L':', L'\\', 0};
        if (GetDriveTypeW(drive) == DRIVE_REMOTE) throw E_ACCESSDENIED;
        ComPtr<IMFByteStream> input;
        require(MFCreateFile(MF_ACCESSMODE_READ, MF_OPENMODE_FAIL_IF_NOT_EXIST, MF_FILEFLAGS_NONE, path, &input));
        ComPtr<IMFAttributes> attrs;
        require(MFCreateAttributes(&attrs, 2));
        require(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE));
        require(attrs->SetUINT32(MF_READWRITE_DISABLE_CONVERTERS, FALSE));
        require(MFCreateSourceReaderFromByteStream(input.Get(), attrs.Get(), &reader));
        require(reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS), FALSE));
        require(reader->SetStreamSelection(video, TRUE));
        ComPtr<IMFMediaType> native, output;
        require(reader->GetNativeMediaType(video, 0, &native));
        UINT32 w = 0, h = 0, num = 0, den = 0;
        require(MFGetAttributeSize(native.Get(), MF_MT_FRAME_SIZE, &w, &h));
        if (!w || !h || w > 8192 || h > 8192 || w * h > 8192u * 4320) throw E_INVALIDARG;
        if (rotate) rotation = static_cast<int>(MFGetAttributeUINT32(native.Get(), MF_MT_VIDEO_ROTATION, 0));
        if (SUCCEEDED(MFGetAttributeRatio(native.Get(), MF_MT_FRAME_RATE, &num, &den)) && num && den)
            nominal = std::clamp<int64_t>(1000000LL * den / num, 1000, 1000000);
        require(MFCreateMediaType(&output));
        require(output->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
        require(output->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32));
        require(reader->SetCurrentMediaType(video, nullptr, output.Get()));
        refresh();
    }

    // Stream headers may refine the format on the first decoded frame. Keep
    // earlier samples only while their memory layout remains compatible.
    void refresh() {
        ComPtr<IMFMediaType> actual;
        UINT32 w = 0, h = 0;
        GUID format{};
        require(reader->GetCurrentMediaType(video, &actual));
        require(actual->GetGUID(MF_MT_SUBTYPE, &format));
        if (format != MFVideoFormat_RGB32) throw MF_E_INVALIDMEDIATYPE;
        require(MFGetAttributeSize(actual.Get(), MF_MT_FRAME_SIZE, &w, &h));
        if (!w || !h || w > 8192 || h > 8192 || w * h > 8192u * 4320) throw E_INVALIDARG;
        // Hardware and software decoders can add macroblock padding (e.g.
        // 960x540 -> 960x544). Keep the visible aperture and validate storage.
        if (!width) { width = static_cast<int>(w); height = static_cast<int>(h); }
        if (w - static_cast<UINT32>(width) > 63 || h - static_cast<UINT32>(height) > 63 ||
            (origin >= 0 && storageHeight != static_cast<int>(h))) throw MF_E_INVALIDMEDIATYPE;
        storageHeight = static_cast<int>(h);
        stride = static_cast<int>(MFGetAttributeUINT32(actual.Get(), MF_MT_DEFAULT_STRIDE, 0));
        if (!stride) require(MFGetStrideForBitmapInfoHeader(MFVideoFormat_RGB32.Data1, w, reinterpret_cast<LONG*>(&stride)));
        if (FAILED(MFGetAttributeRatio(actual.Get(), MF_MT_PIXEL_ASPECT_RATIO, &sarNum, &sarDen)) ||
            !sarNum || !sarDen || sarNum > INT_MAX || sarDen > INT_MAX) sarNum = sarDen = 1;
    }

    void seek(int64_t us) {
        PROPVARIANT pos{};
        pos.vt = VT_I8;
        pos.hVal.QuadPart = us * 10;
        require(reader->SetCurrentPosition(GUID_NULL, pos));
        eof = false;
    }

    bool next(Picture& sample, int64_t& time) {
        for (int tries = 0; tries < 1024 && !eof; ++tries) {
            DWORD flags = 0;
            LONGLONG timestamp = 0;
            Picture next;
            require(reader->ReadSample(video, 0, nullptr, &flags, &timestamp, &next));
            if (flags & MF_SOURCE_READERF_ERROR) throw E_FAIL;
            if (flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) refresh();
            eof = (flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0;
            if (!next || timestamp < 0) continue;
            if (timestamp > maxTime * 10) throw E_INVALIDARG;
            sample = next;
            // Some splitters retain a positive decode lead-in or MPEG-TS
            // offset. The playback clock and our wire protocol start at zero.
            if (origin < 0) origin = timestamp;
            time = std::max<int64_t>(0, timestamp - origin + 5) / 10;
            return true;
        }
        return false;
    }

    int64_t difference(IMFSample* sample, const Thumbnail& reference) const {
        Rows source(sample, width, storageHeight, stride);
        int64_t error = 0;
        for (int y = 0; y < thumbHeight; ++y) {
            const auto* row = source.row((2 * y + 1) * height / (2 * thumbHeight));
            for (int x = 0; x < thumbWidth; ++x) {
                const auto* pixel = row + 4 * ((2 * x + 1) * width / (2 * thumbWidth));
                for (int c = 0; c < 3; ++c)
                    error += std::abs(pixel[c] - reference[4 * (y * thumbWidth + x) + c]);
            }
        }
        return error;
    }

    bool output(IMFSample* sample, int64_t time) const {
        Rows source(sample, width, storageHeight, stride);
        Result header{time, width, height, static_cast<int>(sarNum), static_cast<int>(sarDen)};
        if (rotation == 90 || rotation == 270) {
            std::swap(header.width, header.height);
            std::swap(header.sarNum, header.sarDen);
        }
        std::vector<uint8_t> pixels(static_cast<size_t>(width) * height * 4);
        for (int y = 0; y < height; ++y) {
            const auto* row = source.row(y);
            for (int x = 0; x < width; ++x) {
                int target = y * width + x;
                if (rotation == 90) target = x * height + height - 1 - y;
                else if (rotation == 180) target = width * height - 1 - target;
                else if (rotation == 270) target = (width - 1 - x) * height + y;
                auto* dest = pixels.data() + target * 4;
                memcpy(dest, row + x * 4, 3);
                dest[3] = 255;
            }
        }
        return fwrite(&header, sizeof header, 1, stdout) == 1 &&
               fwrite(pixels.data(), 1, pixels.size(), stdout) == pixels.size();
    }

    // Frame numbers come from decoded presentation timestamps, including for VFR.
    // Keep at most three samples. Large reverse jumps use a second bounded pass.
    bool step(const Request& q, const Thumbnail& reference) {
        const int64_t radius = q.flags & 1 ? 750000 : 0;
        int64_t window = radius + 250000 + nominal * std::max(0, -q.delta);
        for (int attempt = 0; attempt < 5; ++attempt) {
            int64_t start = std::max<int64_t>(0, q.anchor - window);
            if (start < 2000000) start = 0;
            if (start && origin < 0) {
                Picture first;
                int64_t time = 0;
                if (!next(first, time)) return false;
            }
            if (start || attempt) seek(start);
            Picture current, previous, selected;
            std::vector<int64_t> times;
            int best = -1, retained = -1;
            int64_t cost = INT64_MAX, time = 0;
            while (times.size() < 100000 && next(current, time)) {
                const int i = static_cast<int>(times.size());
                int64_t score = std::abs(time - q.anchor);
                if (radius) score += score > radius ? (1LL << 40) : difference(current.Get(), reference) * 1024;
                if (score < cost) { best = i; cost = score; }
                const int requested = std::max(0, best + q.delta);
                if (requested == i || (requested == i - 1 && previous)) {
                    selected = requested == i ? current : previous;
                    retained = requested;
                }
                if (q.delta < 0) previous = current;
                times.push_back(time);
                if (time >= q.anchor + radius && i >= requested) break;
            }
            if (best < 0 || (start && (best + q.delta < 0 || times.front() > q.anchor - radius))) {
                if (!start) return false;
                window = attempt >= 3 ? q.anchor : window * 4;
                continue;
            }
            const int target = std::clamp(best + q.delta, 0, static_cast<int>(times.size()) - 1);
            if (retained == target) return output(selected.Get(), times[target]);
            if (target + 1 == static_cast<int>(times.size())) return output(current.Get(), time);
            current.Reset(); selected.Reset(); previous.Reset();
            seek(start);
            for (int i = 0; i < 100000 && next(current, time) && time <= times[target]; ++i)
                if (time == times[target]) return output(current.Get(), time);
            return false;
        }
        return false;
    }
};
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 2 || _setmode(_fileno(stdin), _O_BINARY) < 0 || _setmode(_fileno(stdout), _O_BINARY) < 0) return 1;
    Request request{};
    Thumbnail reference{};
    if (fread(&request, sizeof request, 1, stdin) != 1 || request.anchor < 0 || request.anchor > maxTime ||
        request.delta < -4096 || request.delta > 4096 || request.flags < 0 || request.flags > 3 ||
        ((request.flags & 1) && fread(reference.data(), 1, reference.size(), stdin) != reference.size())) return 2;
    if (FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED))) return 3;
    int result = 4;
    if (SUCCEEDED(MFStartup(MF_VERSION))) {
        try {
            Reader reader;
            reader.open(argv[1], (request.flags & 2) != 0);
            result = reader.step(request, reference) ? 0 : 5;
        } catch (HRESULT hr) {
            fprintf(stderr, "Media Foundation error 0x%08lx\n", static_cast<unsigned long>(hr));
        } catch (...) { result = 6; }
        MFShutdown();
    }
    CoUninitialize();
    return result;
}
