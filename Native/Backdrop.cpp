// The WPF layered surface contains the sharp text, icons and border. Its sibling
// below it has no backing bitmap. DWM samples the actual desktop for that mask.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d2d1effects.h>
#include <unknwn.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <windows.graphics.effects.interop.h>
#include <windows.ui.composition.interop.h>
#include <DispatcherQueue.h>
#include <memory>

namespace {
using namespace winrt;
using namespace winrt::Windows::UI::Composition;
using namespace winrt::Windows::Graphics::Effects;
namespace abiEffects = ABI::Windows::Graphics::Effects;
namespace sys = winrt::Windows::System;

// Describe the built-in Direct2D effect to Composition without a Win2D runtime.
struct Gaussian : implements<Gaussian, IGraphicsEffect, IGraphicsEffectSource,
                                  abiEffects::IGraphicsEffectD2D1Interop> {
    hstring name{ L"Blur" };
    CompositionEffectSourceParameter input{ L"Background" };
    hstring Name() const { return name; }
    void Name(hstring const& value) { name = value; }
    HRESULT __stdcall GetEffectId(GUID* id) noexcept override {
        *id = CLSID_D2D1GaussianBlur;
        return S_OK;
    }
    HRESULT __stdcall GetNamedPropertyMapping(LPCWSTR key, UINT* index,
        abiEffects::GRAPHICS_EFFECT_PROPERTY_MAPPING* mapping) noexcept override {
        if (wcscmp(key, L"Amount") != 0) return E_INVALIDARG;
        *index = D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION;
        *mapping = abiEffects::GRAPHICS_EFFECT_PROPERTY_MAPPING_DIRECT;
        return S_OK;
    }
    HRESULT __stdcall GetPropertyCount(UINT* count) noexcept override { *count = 3; return S_OK; }
    HRESULT __stdcall GetProperty(UINT index, ABI::Windows::Foundation::IPropertyValue** out) noexcept override {
        try {
            using winrt::Windows::Foundation::PropertyValue;
            winrt::Windows::Foundation::IInspectable v{ nullptr };
            switch (index) {
            case D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION: v = PropertyValue::CreateSingle(1.f); break;
            case D2D1_GAUSSIANBLUR_PROP_OPTIMIZATION:
                v = PropertyValue::CreateUInt32(D2D1_GAUSSIANBLUR_OPTIMIZATION_SPEED); break;
            case D2D1_GAUSSIANBLUR_PROP_BORDER_MODE:
                v = PropertyValue::CreateUInt32(D2D1_BORDER_MODE_HARD); break;
            default: return E_INVALIDARG;
            }
            return winrt::get_unknown(v)->QueryInterface(IID_PPV_ARGS(out));
        } catch (...) { return to_hresult(); }
    }
    HRESULT __stdcall GetSourceCount(UINT* count) noexcept override { *count = 1; return S_OK; }
    HRESULT __stdcall GetSource(UINT index, abiEffects::IGraphicsEffectSource** out) noexcept override {
        if (index != 0) return E_INVALIDARG;
        return winrt::get_unknown(input)->QueryInterface(IID_PPV_ARGS(out));
    }
};

struct Engine {
    Compositor compositor;
    CompositionEffectFactory factory{ nullptr };

    Engine() {
        factory = compositor.CreateEffectFactory(make<Gaussian>(), { L"Blur.Amount" });
        check_hresult(factory.ExtendedError());
    }
};

// Keep the queue alive across closing and reopening panels on the WPF dispatcher.
std::shared_ptr<Engine> GetEngine() {
    static sys::DispatcherQueueController controller{ nullptr };
    if (!sys::DispatcherQueue::GetForCurrentThread()) {
        DispatcherQueueOptions options{ sizeof(options), DQTYPE_THREAD_CURRENT, DQTAT_COM_NONE };
        check_hresult(CreateDispatcherQueueController(options,
            reinterpret_cast<PDISPATCHERQUEUECONTROLLER*>(put_abi(controller))));
    }
    static std::weak_ptr<Engine> shared;
    auto engine = shared.lock();
    if (!engine) shared = engine = std::make_shared<Engine>();
    return engine;
}
}

struct Backdrop {
    HWND window{};
    std::shared_ptr<Engine> engine;
    Desktop::DesktopWindowTarget target{ nullptr };
    SpriteVisual visual{ nullptr };
    CompositionEffectBrush brush{ nullptr };
    float lastRadius = -1, lastOpacity = -1;
    ~Backdrop() {
        target = nullptr;
        if (window) DestroyWindow(window);
    }
};

#define API extern "C" __declspec(dllexport)
API HRESULT CreateBackdrop(Backdrop** result, HWND* handle) noexcept {
    try {
        auto mask = std::make_unique<Backdrop>();
        mask->window = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP |
            WS_EX_TRANSPARENT, L"STATIC", nullptr, WS_POPUP, 0, 0, 1, 1, nullptr, nullptr, nullptr, nullptr);
        if (!mask->window) return E_FAIL;
        mask->engine = GetEngine();
        auto& compositor = mask->engine->compositor;
        auto interop = compositor.as<ABI::Windows::UI::Composition::Desktop::ICompositorDesktopInterop>();
        check_hresult(interop->CreateDesktopWindowTarget(mask->window, false,
            reinterpret_cast<ABI::Windows::UI::Composition::Desktop::IDesktopWindowTarget**>(put_abi(mask->target))));
        mask->brush = mask->engine->factory.CreateBrush();
        mask->brush.SetSourceParameter(L"Background", compositor.CreateBackdropBrush());
        mask->visual = compositor.CreateSpriteVisual();
        mask->visual.Brush(mask->brush);
        mask->visual.RelativeSizeAdjustment({ 1.f, 1.f });
        mask->target.Root(mask->visual);
        *handle = mask->window;
        *result = mask.release();
        return S_OK;
    } catch (...) { return to_hresult(); }
}

API HRESULT SetBackdropBlur(Backdrop* mask, float radius, float opacity) noexcept {
    try {
        if (radius != mask->lastRadius) {
            // Three standard deviations cover the requested sampling radius.
            mask->brush.Properties().InsertScalar(L"Blur.Amount", radius / 3.f);
            mask->lastRadius = radius;
        }
        if (opacity != mask->lastOpacity) {
            mask->visual.Opacity(opacity);
            mask->lastOpacity = opacity;
        }
        return S_OK;
    } catch (...) { return to_hresult(); }
}

API void DestroyBackdrop(Backdrop* mask) noexcept { delete mask; }
