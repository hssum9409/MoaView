#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellscalingapi.h>
#include <dxgi1_6.h>
#include <d3d11.h>
#include <d2d1_1.h>
#include <wrl/client.h>
#include <algorithm>
#include <memory>
#include <vector>
#include <cmath>

using Microsoft::WRL::ComPtr;
#define MOA extern "C" __declspec(dllexport)

// Always describe the Windows desktop output currently hosting the window.
// Supported, enabled and the actual DXGI output transfer are separate states.
struct Monitor {
    RECT bounds, work;
    UINT primary, dpi, depth, advancedSupported, advancedEnabled, hdrActive;
    float peakNits;
    WCHAR device[CCHDEVICENAME], profile[MAX_PATH];
};

static void advancedColor(Monitor& monitor)
{
    UINT32 count = 0, modes = 0;
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &count, &modes) != ERROR_SUCCESS ||
        !count || count > 1024 || !modes || modes > 8192) return;
    std::vector<DISPLAYCONFIG_PATH_INFO> paths(count);
    std::vector<DISPLAYCONFIG_MODE_INFO> modeInfo(modes);
    if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &count, paths.data(), &modes, modeInfo.data(), nullptr) != ERROR_SUCCESS) return;
    for (UINT32 i = 0; i < count; ++i) {
        const auto& path = paths[i];
        DISPLAYCONFIG_SOURCE_DEVICE_NAME source = {};
        source.header = {DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, sizeof(source), path.sourceInfo.adapterId, path.sourceInfo.id};
        if (DisplayConfigGetDeviceInfo(&source.header) != ERROR_SUCCESS ||
            _wcsicmp(source.viewGdiDeviceName, monitor.device)) continue;
        DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO color = {};
        color.header = {DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO, sizeof(color), path.targetInfo.adapterId, path.targetInfo.id};
        if (DisplayConfigGetDeviceInfo(&color.header) == ERROR_SUCCESS) {
            monitor.advancedSupported = color.advancedColorSupported;
            monitor.advancedEnabled = color.advancedColorEnabled;
            monitor.depth = color.bitsPerColorChannel;
        }
        return;
    }
}

static void outputInfo(HMONITOR handle, Monitor& monitor)
{
    ComPtr<IDXGIFactory1> factory;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) return;
    ComPtr<IDXGIAdapter1> adapter;
    for (UINT i = 0; SUCCEEDED(factory->EnumAdapters1(i, adapter.ReleaseAndGetAddressOf())); ++i) {
        ComPtr<IDXGIOutput> output;
        for (UINT j = 0; SUCCEEDED(adapter->EnumOutputs(j, output.ReleaseAndGetAddressOf())); ++j) {
            ComPtr<IDXGIOutput6> current;
            DXGI_OUTPUT_DESC1 desc = {};
            if (FAILED(output.As(&current)) || FAILED(current->GetDesc1(&desc)) || desc.Monitor != handle) continue;
            monitor.depth = desc.BitsPerColor;
            monitor.hdrActive = desc.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;
            monitor.peakNits = desc.MaxLuminance;
            return;
        }
    }
}

struct Selection { int index; HMONITOR handle; };
static BOOL CALLBACK selectMonitor(HMONITOR handle, HDC, LPRECT, LPARAM cookie)
{
    auto& pick = *reinterpret_cast<Selection*>(cookie);
    if (pick.index-- != 0) return TRUE;
    pick.handle = handle;
    return FALSE;
}

MOA int moa_monitor(HMONITOR handle, int index, Monitor* result) noexcept
{
    if (!result) return 0;
    try {
        if (!handle && index >= 0) {
            Selection pick = {index, nullptr};
            EnumDisplayMonitors(nullptr, nullptr, selectMonitor, reinterpret_cast<LPARAM>(&pick));
            handle = pick.handle;
        }
        MONITORINFOEXW info = {};
        info.cbSize = sizeof(info);
        if (!handle || !GetMonitorInfoW(handle, &info)) return 0;
        *result = {};
        result->bounds = info.rcMonitor;
        result->work = info.rcWork;
        result->primary = !!(info.dwFlags & MONITORINFOF_PRIMARY);
        wcscpy_s(result->device, info.szDevice);
        UINT y;
        if (FAILED(GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, &result->dpi, &y))) result->dpi = 96;
        advancedColor(*result);
        outputInfo(handle, *result);
        HDC dc = CreateDCW(L"DISPLAY", info.szDevice, nullptr, nullptr);
        if (dc) {
            DWORD size = MAX_PATH;
            if (!GetICMProfileW(dc, &size, result->profile)) result->profile[0] = 0;
            DeleteDC(dc);
        }
        return 1;
    }
    catch (...) { return 0; }
}

// A separate DXGI swap chain can carry linear values outside the SDR range.
// It covers only the photo viewport. WPF owns input and all surrounding UI.
struct RenderArgs {
    int x, y, width, height;
    float m11, m12, m21, m22, dx, dy;
    int nearest;
};

static LRESULT CALLBACK surfaceProc(HWND window, UINT message, WPARAM w, LPARAM l)
{
    if (message == WM_NCHITTEST) return HTTRANSPARENT;
    if (message == WM_ERASEBKGND) return 1;
    return DefWindowProcW(window, message, w, l);
}

class Surface {
    HWND window = nullptr;
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> gpu;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<ID2D1DeviceContext> painter;
    ComPtr<ID2D1Bitmap1> picture;
    int width = 0, height = 0;
    static constexpr DXGI_FORMAT Format = DXGI_FORMAT_R16G16B16A16_FLOAT;

    HRESULT resize(int w, int h)
    {
        if (width == w && height == h) return S_OK;
        painter->SetTarget(nullptr);
        HRESULT hr = swap->ResizeBuffers(0, w, h, Format, 0);
        if (FAILED(hr)) return hr;
        ComPtr<IDXGISurface> buffer;
        hr = swap->GetBuffer(0, IID_PPV_ARGS(&buffer));
        if (FAILED(hr)) return hr;
        auto props = D2D1::BitmapProperties1(D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
            D2D1::PixelFormat(Format, D2D1_ALPHA_MODE_IGNORE), 96, 96);
        ComPtr<ID2D1Bitmap1> target;
        hr = painter->CreateBitmapFromDxgiSurface(buffer.Get(), &props, &target);
        if (FAILED(hr)) return hr;
        painter->SetTarget(target.Get());
        width = w;
        height = h;
        return S_OK;
    }

    // Optional QA readback from the actual FP16 back buffer before presentation.
    HRESULT sampleCenter(unsigned short* sample)
    {
        ComPtr<ID3D11Texture2D> buffer, staging;
        HRESULT hr = swap->GetBuffer(0, IID_PPV_ARGS(&buffer));
        if (FAILED(hr)) return hr;
        D3D11_TEXTURE2D_DESC desc = {};
        desc.Width = desc.Height = desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
        desc.Format = Format;
        desc.Usage = D3D11_USAGE_STAGING;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        hr = device->CreateTexture2D(&desc, nullptr, &staging);
        if (FAILED(hr)) return hr;
        UINT x = width/2, y = height/2;
        D3D11_BOX box = {x, y, 0, x+1, y+1, 1};
        gpu->CopySubresourceRegion(staging.Get(), 0, 0, 0, 0, buffer.Get(), 0, &box);
        D3D11_MAPPED_SUBRESOURCE data = {};
        hr = gpu->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &data);
        if (FAILED(hr)) return hr;
        memcpy(sample, data.pData, 8);
        gpu->Unmap(staging.Get(), 0);
        return S_OK;
    }

public:
    ~Surface()
    {
        picture.Reset();
        painter.Reset();
        swap.Reset();
        if (window) DestroyWindow(window);
    }

    HRESULT init(HWND parent)
    {
        WNDCLASSW wc = {};
        wc.lpfnWndProc = surfaceProc;
        wc.hInstance = GetModuleHandleW(nullptr);
        wc.lpszClassName = L"MoaView.Hdr.Photo";
        if (!RegisterClassW(&wc) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) return E_FAIL;
        window = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_NOPARENTNOTIFY, wc.lpszClassName, L"",
             WS_CHILD | WS_DISABLED, 0, 0, 2, 2, parent, nullptr, wc.hInstance, nullptr);
        if (!window) return E_FAIL;
        HRESULT hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &gpu);
        if (FAILED(hr)) {
            hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &gpu);
            if (FAILED(hr)) return hr;
        }
        ComPtr<IDXGIDevice> dxgi;
        ComPtr<IDXGIAdapter> adapter;
        ComPtr<IDXGIFactory2> factory;
        if (FAILED(hr = device.As(&dxgi)) || FAILED(hr = dxgi->GetAdapter(&adapter)) ||
            FAILED(hr = adapter->GetParent(IID_PPV_ARGS(&factory)))) return hr;
        DXGI_SWAP_CHAIN_DESC1 desc = {};
        desc.Width = desc.Height = 2;
        desc.Format = Format;
        desc.SampleDesc.Count = 1;
        desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.BufferCount = 2;
        desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
        desc.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
        hr = factory->CreateSwapChainForHwnd(device.Get(), window, &desc, nullptr, nullptr, &swap);
        if (FAILED(hr)) return hr;
        factory->MakeWindowAssociation(window, DXGI_MWA_NO_ALT_ENTER);
        ComPtr<IDXGISwapChain3> chain;
        if (FAILED(hr = swap.As(&chain))) return hr;
        hr = chain->SetColorSpace1(DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709);
        if (FAILED(hr)) return hr;
        ComPtr<ID2D1Device> drawing;
        hr = D2D1CreateDevice(dxgi.Get(), nullptr, &drawing);
        if (FAILED(hr)) return hr;
        return drawing->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &painter);
    }

    HRESULT upload(const unsigned char* data, UINT w, UINT h, UINT bytes)
    {
        if (!data || !w || !h || w > painter->GetMaximumBitmapSize() || h > painter->GetMaximumBitmapSize() ||
            static_cast<UINT64>(w)*h*8 != bytes) return E_INVALIDARG;
        auto props = D2D1::BitmapProperties1(D2D1_BITMAP_OPTIONS_NONE,
            D2D1::PixelFormat(Format, D2D1_ALPHA_MODE_PREMULTIPLIED), 96, 96);
        picture.Reset();
        return painter->CreateBitmap(D2D1::SizeU(w, h), data, w*8, &props, &picture);
    }

    HRESULT draw(const RenderArgs& arg, unsigned short* sample)
    {
        if (!picture || arg.width <= 0 || arg.height <= 0 || arg.width > 16384 || arg.height > 16384)
            return E_INVALIDARG;
        HRESULT hr = resize(arg.width, arg.height);
        if (FAILED(hr)) return hr;
        painter->BeginDraw();
        painter->Clear(D2D1::ColorF(.005f,.006f,.008f,1.f));
        painter->SetTransform(D2D1::Matrix3x2F(arg.m11, arg.m12, arg.m21, arg.m22, arg.dx, arg.dy));
        painter->DrawBitmap(picture.Get(), nullptr, 1.f,
            arg.nearest ? D2D1_INTERPOLATION_MODE_NEAREST_NEIGHBOR : D2D1_INTERPOLATION_MODE_LINEAR, nullptr, nullptr);
        hr = painter->EndDraw();
        if (FAILED(hr)) return hr;
        if (sample && FAILED(hr = sampleCenter(sample))) return hr;
        if (!SetWindowPos(window, HWND_TOP, arg.x, arg.y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW)) return E_FAIL;
        return swap->Present(0, 0);
    }
};

MOA HRESULT moa_hdr_create(HWND parent, Surface** result) noexcept
{
    if (!parent || !result || !IsWindow(parent)) return E_INVALIDARG;
    *result = nullptr;
    try {
        auto instance = std::make_unique<Surface>();
        HRESULT hr = instance->init(parent);
        if (SUCCEEDED(hr)) *result = instance.release();
        return hr;
    }
    catch (...) { return E_FAIL; }
}

MOA HRESULT moa_hdr_upload(Surface* surface, const unsigned char* data, UINT w, UINT h, UINT bytes) noexcept
{
    try { return surface ? surface->upload(data, w, h, bytes) : E_INVALIDARG; }
    catch (...) { return E_FAIL; }
}

MOA HRESULT moa_hdr_draw(Surface* surface, const RenderArgs* args, unsigned short* sample) noexcept
{
    try { return surface && args ? surface->draw(*args, sample) : E_INVALIDARG; }
    catch (...) { return E_FAIL; }
}

MOA void moa_hdr_destroy(Surface* surface) noexcept
{
    delete surface;
}
