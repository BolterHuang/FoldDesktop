// Windows 10+ DirectComposition. All calls originate on the WPF dispatcher.
#include <windows.h>
#include <d3d11.h>
#include <dcomp.h>
#include <wrl/client.h>
#include <new>
#include <memory>
#include <vector>

using Microsoft::WRL::ComPtr;
#define CHECK(expr) do { HRESULT status = (expr); if (FAILED(status)) return status; } while (0)
#define API extern "C" __declspec(dllexport)

struct Device {
    ComPtr<ID3D11Device> d3d;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDCompositionDevice> composition;

    HRESULT Initialize() {
        CHECK(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr, 0, D3D11_SDK_VERSION, &d3d, nullptr, &context));
        ComPtr<IDXGIDevice> dxgi;
        CHECK(d3d.As(&dxgi));
        return DCompositionCreateDevice(dxgi.Get(), IID_PPV_ARGS(&composition));
    }
};

struct Member {
    ComPtr<IDCompositionSurface> icon, label;
    ComPtr<IDCompositionVisual> group, picture, caption;
    ComPtr<IDCompositionScaleTransform> scale;
    ComPtr<IDCompositionEffectGroup> imageOpacity, textOpacity;

    HRESULT Prepare(IDCompositionDevice* device) {
        if (group) return S_OK;
        ComPtr<IDCompositionVisual> parent;
        CHECK(device->CreateVisual(&parent));
        CHECK(device->CreateVisual(&picture));
        CHECK(device->CreateVisual(&caption));
        CHECK(device->CreateScaleTransform(&scale));
        CHECK(device->CreateEffectGroup(&imageOpacity));
        CHECK(device->CreateEffectGroup(&textOpacity));
        CHECK(picture->SetEffect(imageOpacity.Get()));
        CHECK(caption->SetEffect(textOpacity.Get()));
        CHECK(parent->SetTransform(scale.Get()));
        CHECK(parent->AddVisual(picture.Get(), FALSE, nullptr));
        CHECK(parent->AddVisual(caption.Get(), TRUE, nullptr));
        group = parent;
        return S_OK;
    }
};

struct Layer {
    std::shared_ptr<Device> device;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> root;
    std::vector<Member> members;
};

API HRESULT CreateMemberMotion(HWND window, Layer** result) noexcept {
    static std::weak_ptr<Device> shared;
    try {
        auto layer = std::make_unique<Layer>();
        layer->device = shared.lock();
        if (!layer->device || FAILED(layer->device->d3d->GetDeviceRemovedReason())) {
            layer->device = std::make_shared<Device>();
            CHECK(layer->device->Initialize());
            shared = layer->device;
        }
        auto& device = layer->device->composition;
        CHECK(device->CreateTargetForHwnd(window, TRUE, &layer->target));
        CHECK(device->CreateVisual(&layer->root));
        CHECK(layer->target->SetRoot(layer->root.Get()));
        *result = layer.release();
        return S_OK;
    } catch (...) { return E_OUTOFMEMORY; }
}

API void DestroyMotion(Layer* layer) noexcept {
    layer->target->SetRoot(nullptr);
    layer->device->composition->Commit();
    delete layer;
}

API HRESULT ClearMotion(Layer* layer) noexcept {
    CHECK(layer->root->RemoveAllVisuals());
    return layer->device->composition->Commit();
}

// BeginDraw may return an offset into a larger allocation. Update only that sub-rectangle.
static HRESULT Upload(Device& device, const BYTE* pixels, UINT width, UINT height,
                      IDCompositionSurface** output) {
    ComPtr<IDCompositionSurface> surface;
    CHECK(device.composition->CreateSurface(width, height, DXGI_FORMAT_B8G8R8A8_UNORM,
        DXGI_ALPHA_MODE_PREMULTIPLIED, &surface));
    POINT offset{};
    ComPtr<IDXGISurface> dxgi;
    CHECK(surface->BeginDraw(nullptr, IID_PPV_ARGS(&dxgi), &offset));
    ComPtr<ID3D11Texture2D> texture;
    HRESULT hr = dxgi.As(&texture);
    if (SUCCEEDED(hr)) {
        UINT x = offset.x, y = offset.y;
        D3D11_BOX box{ x, y, 0, x + width, y + height, 1 };
        device.context->UpdateSubresource(texture.Get(), 0, &box, pixels, width * 4, 0);
    }
    CHECK(surface->EndDraw());
    CHECK(hr);
    return surface.CopyTo(output);
}

API HRESULT SetMotionIcon(Layer* layer, int index, const BYTE* pixels, int side) noexcept {
    if (index < 0 || !pixels || side < 1) return E_INVALIDARG;
    const auto count = static_cast<size_t>(index) + 1;
    try {
        if (layer->members.size() < count) layer->members.resize(count);
    } catch (...) { return E_OUTOFMEMORY; }
    ComPtr<IDCompositionSurface> icon;
    CHECK(Upload(*layer->device, pixels, side, side, &icon));
    auto& member = layer->members[index];
    CHECK(member.Prepare(layer->device->composition.Get()));
    CHECK(member.picture->SetContent(icon.Get()));
    member.icon = icon;
    return S_OK;
}

API HRESULT SetMotionLabel(Layer* layer, int index, const BYTE* pixels, int width, int height,
                           float x, float y, float pixelSize) noexcept {
    if (index < 0 || static_cast<size_t>(index) >= layer->members.size() ||
        !pixels || width < 1 || height < 1 || pixelSize <= 0) return E_INVALIDARG;
    ComPtr<IDCompositionSurface> label;
    CHECK(Upload(*layer->device, pixels, width, height, &label));
    auto& member = layer->members[index];
    // Physical text pixels to the same local DIPs as the icon, before the shared animation.
    CHECK(member.Prepare(layer->device->composition.Get()));
    CHECK(member.caption->SetTransform(D2D_MATRIX_3X2_F{ pixelSize, 0, 0, pixelSize, x, y }));
    CHECK(member.caption->SetContent(label.Get()));
    member.label = label;
    return S_OK;
}

struct Sample { float x, y, scale, alpha, reveal; };

// Adjacent points supply the endpoint velocities for a continuous cubic Hermite curve.
// DWM evaluates the curve at display refresh time, independently of the UI message pump.
static HRESULT Curve(IDCompositionDevice* device, const Sample* points, float Sample::*field,
                     int count, double seconds, IDCompositionAnimation** output) {
    ComPtr<IDCompositionAnimation> animation;
    CHECK(device->CreateAnimation(&animation));
    double dt = seconds / (count - 1);
    const float rate = static_cast<float>(1.0 / dt);
    auto at = [&](int i) { return points[i].*field; };
    for (int i = 0; i + 1 < count; ++i) {
        float a = at(i), b = at(i + 1), d = b - a;
        float m = i == 0 ? d : (b - at(i - 1)) * .5f;
        float n = i + 2 == count ? d : (at(i + 2) - a) * .5f;
        if (d == 0) m = n = 0;
        CHECK(animation->AddCubic(i * dt, a, m * rate, (3*d - 2*m - n) * rate*rate,
            (m + n - 2*d) * rate*rate*rate));
    }
    CHECK(animation->End(seconds, at(count - 1)));
    return animation.CopyTo(output);
}

API HRESULT PlayMotion(Layer* layer, int count,
                       const Sample* samples, int steps, double seconds) noexcept {
    if (!samples || count < 1 || static_cast<size_t>(count) > layer->members.size() || steps < 2 || seconds <= 0)
        return E_INVALIDARG;
    auto& engine = *layer->device;
    auto device = engine.composition.Get();
    // Reattach the cached pairs and replace all curves in one atomic commit.
    CHECK(layer->root->RemoveAllVisuals());
    for (int i = 0; i < count; ++i) {
        const auto& member = layer->members[i];
        if (!member.group || !member.icon || !member.label) return E_INVALIDARG;
        ComPtr<IDCompositionAnimation> x, y, zoom, alpha;
        auto track = samples + i * steps;
        CHECK(Curve(device, track, &Sample::x, steps, seconds, &x));
        CHECK(Curve(device, track, &Sample::y, steps, seconds, &y));
        CHECK(Curve(device, track, &Sample::scale, steps, seconds, &zoom));
        CHECK(Curve(device, track, &Sample::alpha, steps, seconds, &alpha));
        CHECK(member.group->SetOffsetX(x.Get()));
        CHECK(member.group->SetOffsetY(y.Get()));
        CHECK(member.scale->SetScaleX(zoom.Get()));
        CHECK(member.scale->SetScaleY(zoom.Get()));
        CHECK(member.imageOpacity->SetOpacity(alpha.Get()));
        // Only the three cover icons stay visible when folded. All other pairs
        // share one opacity curve as well as their parent's position and scale.
        if (track[0].alpha == track[0].reveal && track[steps-1].alpha == track[steps-1].reveal) {
            CHECK(member.textOpacity->SetOpacity(alpha.Get()));
        } else {
            ComPtr<IDCompositionAnimation> reveal;
            CHECK(Curve(device, track, &Sample::reveal, steps, seconds, &reveal));
            CHECK(member.textOpacity->SetOpacity(reveal.Get()));
        }
        CHECK(layer->root->AddVisual(member.group.Get(), FALSE, nullptr));
    }
    return device->Commit();
}
