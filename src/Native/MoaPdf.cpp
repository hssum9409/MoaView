// Runs only in the decode job. The OS PDF component consumes a read-only local
// stream (including a seekable in-memory ZIP member) and rasterizes one page.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlwapi.h>
#include <shcore.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Data.Pdf.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <winrt/Windows.UI.h>
#include <algorithm>
#include <cmath>
#include <memory>

namespace {
using namespace winrt;
using namespace Windows::Data::Pdf;
using namespace Windows::Storage::Streams;
using namespace Windows::Graphics::Imaging;

struct Document {
    IRandomAccessStream stream{nullptr};
    PdfDocument pdf{nullptr};
};

struct Apartment {
    Apartment() { init_apartment(apartment_type::multi_threaded); }
    ~Apartment() { uninit_apartment(); }
};

struct Pixels {
    com_array<uint8_t> data;
};
}

extern "C" __declspec(dllexport) HRESULT MoaPdfOpen(const wchar_t* file, const BYTE* content,
        int length, Document** result, int* count) noexcept {
    try {
        Apartment scope;
        com_ptr<IStream> source;
        if (file) {
            check_hresult(SHCreateStreamOnFileEx(file, STGM_READ | STGM_SHARE_DENY_WRITE,
                FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, source.put()));
        } else {
            if (!content || length <= 0 || length > 256 * 1024 * 1024) return E_INVALIDARG;
            source.attach(SHCreateMemStream(content, static_cast<UINT>(length)));
            if (!source) return E_OUTOFMEMORY;
        }
        auto document = std::make_unique<Document>();
        check_hresult(CreateRandomAccessStreamOverStream(source.get(), BSOS_DEFAULT,
            guid_of<IRandomAccessStream>(), put_abi(document->stream)));
        document->pdf = PdfDocument::LoadFromStreamAsync(document->stream).get();
        auto pages = document->pdf.PageCount();
        if (!pages || pages > 12000) return E_BOUNDS;
        *count = static_cast<int>(pages);
        *result = document.release();
        return S_OK;
    } catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) HRESULT MoaPdfRead(Document* doc, int index, int edge, int* width,
        int* height, Pixels** result, const uint8_t** bytes) noexcept {
    try {
        Apartment scope;
        if (!doc || index < 0 || static_cast<uint32_t>(index) >= doc->pdf.PageCount()) return E_INVALIDARG;
        auto page = doc->pdf.GetPage(index);
        auto size = page.Size();
        if (!(size.Width > 0 && size.Height > 0 && std::isfinite(size.Width) && std::isfinite(size.Height)))
            return E_INVALIDARG;
        double ratio = std::clamp(edge, 1, 4096) / static_cast<double>(std::max(size.Width, size.Height));
        int w = std::max(1, static_cast<int>(std::round(size.Width * ratio)));
        int h = std::max(1, static_cast<int>(std::round(size.Height * ratio)));
        PdfPageRenderOptions options;
        options.DestinationWidth(w);
        options.DestinationHeight(h);
        options.BackgroundColor(Windows::UI::Color{255,255,255,255});
        options.BitmapEncoderId(BitmapEncoder::BmpEncoderId());
        InMemoryRandomAccessStream output;
        page.RenderToStreamAsync(output, options).get();
        page.Close();
        output.Seek(0);
        auto bitmap = BitmapDecoder::CreateAsync(output).get();
        if (bitmap.PixelWidth() != static_cast<uint32_t>(w) || bitmap.PixelHeight() != static_cast<uint32_t>(h))
            return E_UNEXPECTED;
        auto pixels = std::make_unique<Pixels>();
        pixels->data = bitmap.GetPixelDataAsync(BitmapPixelFormat::Bgra8, BitmapAlphaMode::Ignore,
            BitmapTransform(), ExifOrientationMode::IgnoreExifOrientation, ColorManagementMode::DoNotColorManage)
            .get().DetachPixelData();
        if (pixels->data.size() != static_cast<uint32_t>(w * h * 4)) return E_UNEXPECTED;
        for (uint32_t i = 3; i < pixels->data.size(); i += 4) pixels->data[i] = 255;
        *width = w;
        *height = h;
        *bytes = pixels->data.data();
        *result = pixels.release();
        return S_OK;
    } catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) void MoaPdfFree(Pixels* pixels) noexcept { delete pixels; }

extern "C" __declspec(dllexport) void MoaPdfClose(Document* doc) noexcept {
    try {
        Apartment scope;
        delete doc;
    } catch (...) {}
}
