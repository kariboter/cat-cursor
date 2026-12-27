#include <windows.h>
#include <initguid.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <wrl/client.h>

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <memory>
#include <mutex>
#include <new>
#include <vector>

namespace {
using Microsoft::WRL::ComPtr;

constexpr DXGI_FORMAT ColorFormat = DXGI_FORMAT_B8G8R8A8_UNORM;
constexpr int UniformBytes = 17 * 16;
constexpr int PreviewUniformBytes = UniformBytes + 7 * 16;
constexpr UINT PrimitiveBytes = 8 * 16;
constexpr UINT MaxPrimitives = 100;
constexpr UINT PrimitiveOffset = 512;
static_assert(PreviewUniformBytes <= PrimitiveOffset);
constexpr UINT UploadBytes = PrimitiveOffset + MaxPrimitives * PrimitiveBytes;
constexpr UINT MaxBytecodeBytes = 16 * 1024 * 1024;
constexpr UINT AgilityVersion = 621;
constexpr auto HighestShaderModel = static_cast<D3D_SHADER_MODEL>(0x6A);
constexpr size_t FrameCount = 3;
constexpr UINT BackBufferCount = 2;
constexpr UINT64 RemovedFence = UINT64_MAX;
static_assert((UploadBytes % D3D12_CONSTANT_BUFFER_DATA_PLACEMENT_ALIGNMENT) == 0);

struct CloseWin32Handle {
    void operator()(void* handle) const noexcept { CloseHandle(handle); }
};
using Win32Handle = std::unique_ptr<void, CloseWin32Handle>;

struct Bytecode {
    const void* data;
    int bytes;

    [[nodiscard]] bool Valid() const noexcept {
        return data && bytes > 0 && static_cast<UINT>(bytes) <= MaxBytecodeBytes;
    }

    [[nodiscard]] D3D12_SHADER_BYTECODE View() const noexcept {
        return { data, static_cast<SIZE_T>(bytes) };
    }
};

[[nodiscard]] bool ValidSize(int width, int height) noexcept {
    return width > 0 && height > 0 && width <= D3D12_REQ_TEXTURE2D_U_OR_V_DIMENSION &&
        height <= D3D12_REQ_TEXTURE2D_U_OR_V_DIMENSION;
}

[[nodiscard]] bool ValidRect(int width, int height, int x, int y, int w, int h) noexcept {
    return w > 0 && h > 0 && w <= width && h <= height && x >= 0 && y >= 0 && x <= width - w && y <= height - h;
}

[[nodiscard]] D3D12_HEAP_PROPERTIES Heap(D3D12_HEAP_TYPE type) noexcept {
    D3D12_HEAP_PROPERTIES heap{};
    heap.Type = type;
    heap.CreationNodeMask = 1;
    heap.VisibleNodeMask = 1;
    return heap;
}

[[nodiscard]] D3D12_RESOURCE_DESC Texture(int width, int height, D3D12_RESOURCE_FLAGS flags) noexcept {
    D3D12_RESOURCE_DESC desc{};
    desc.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    desc.Width = static_cast<UINT64>(width);
    desc.Height = static_cast<UINT>(height);
    desc.DepthOrArraySize = desc.MipLevels = 1;
    desc.SampleDesc.Count = 1;
    desc.Format = ColorFormat;
    desc.Flags = flags;
    return desc;
}

[[nodiscard]] D3D12_RESOURCE_BARRIER Transition(ID3D12Resource* resource,
    D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) noexcept {
    D3D12_RESOURCE_BARRIER barrier{};
    barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition = { resource, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, before, after };
    return barrier;
}

[[nodiscard]] D3D12_TEXTURE_COPY_LOCATION Location(ID3D12Resource* resource) noexcept {
    D3D12_TEXTURE_COPY_LOCATION location{};
    location.pResource = resource;
    location.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    return location;
}

[[nodiscard]] D3D12_TEXTURE_COPY_LOCATION Location(ID3D12Resource* buffer,
    const D3D12_PLACED_SUBRESOURCE_FOOTPRINT& footprint) noexcept {
    D3D12_TEXTURE_COPY_LOCATION location{};
    location.pResource = buffer;
    location.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    location.PlacedFootprint = footprint;
    return location;
}

[[nodiscard]] D3D12_BOX CopyBox(int x, int y, int w, int h) noexcept {
    return { static_cast<UINT>(x), static_cast<UINT>(y), 0,
        static_cast<UINT>(x + w), static_cast<UINT>(y + h), 1 };
}

#include "Gpu.h"

class Backend;

struct Surface {
    Backend* owner = nullptr;
    int width = 0;
    int height = 0;
    ComPtr<IDXGISwapChain3> swap;
    ComPtr<ID3D12DescriptorHeap> rtvs;
    std::array<ComPtr<ID3D12Resource>, BackBufferCount> buffers;
    std::array<D3D12_CPU_DESCRIPTOR_HANDLE, BackBufferCount> handles{};
    Win32Handle latency;
    bool presentCredit = false;
    UINT64 lastUse = 0;
    std::unique_ptr<Surface> next;

    [[nodiscard]] HRESULT CheckPresent() noexcept;
};

HRESULT Surface::CheckPresent() noexcept {
    if (presentCredit) return S_OK;
    DWORD status = WaitForSingleObject(latency.get(), 0);
    if (status == WAIT_TIMEOUT) return DXGI_ERROR_WAS_STILL_DRAWING;
    if (status != WAIT_OBJECT_0) return HRESULT_FROM_WIN32(GetLastError());
    presentCredit = true;
    return S_OK;
}

struct Page {
    Backend* owner = nullptr;
    int width = 0;
    int height = 0;
    ComPtr<ID3D12Resource> texture;
    UINT64 lastUse = 0;
    std::unique_ptr<Page> next;
};

struct Frame {
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12Resource> effectUpload;
    UINT64 effectCapacity = 0;
    UINT64 lastUse = 0;
};

#include "Readback.h"

class Backend final {
public:
    [[nodiscard]] HRESULT Initialize(Bytecode vertex, const std::array<Bytecode, 3>& pixels);
    [[nodiscard]] HRESULT CreateSurface(int width, int height, void** surface, void** swapchain);
    [[nodiscard]] HRESULT CreatePage(int width, int height, void** page);
    [[nodiscard]] HRESULT CanSubmit() const noexcept;
    [[nodiscard]] HRESULT Draw(Surface* surface, int width, int height, int x, int y, int w, int h,
        const void* uniforms, int uniformBytes, const void* primitives, int primitiveBytes, int variant,
        void* pixels, Page* page, int pageX, int pageY) noexcept;
    [[nodiscard]] HRESULT Replay(Surface* surface, Page* page, int pageX, int pageY, int x, int y, int w, int h) noexcept;
    [[nodiscard]] HRESULT Upload(Surface* surface, const void* pixels) noexcept;
    [[nodiscard]] HRESULT Runtime(int* sdk, int* shaderModel) const noexcept;
    void Retire(std::unique_ptr<Surface> surface) noexcept;
    void Retire(std::unique_ptr<Page> page) noexcept;
    ~Backend() noexcept;

private:
    [[nodiscard]] HRESULT CreateRootSignature() noexcept;
    [[nodiscard]] HRESULT CreatePipeline(Bytecode vertex, Bytecode pixel, size_t variant) noexcept;
    [[nodiscard]] HRESULT Pipeline(size_t variant) noexcept;
    [[nodiscard]] HRESULT AcquireFrame(size_t& slot, bool block) noexcept;
    [[nodiscard]] HRESULT Begin(size_t slot, ID3D12PipelineState* pipeline) noexcept;
    [[nodiscard]] HRESULT End(size_t slot, Surface* surface, Page* page = nullptr) noexcept;
    void Barrier(ID3D12Resource* resource, D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) const noexcept;
    void DrawModel(D3D12_CPU_DESCRIPTOR_HANDLE rtv, int x, int y, int w, int h, size_t slot) const noexcept;
    void Collect(UINT64 completed) noexcept;

    std::shared_ptr<Gpu> gpu_;
    ComPtr<ID3D12GraphicsCommandList> list_;
    ComPtr<ID3D12RootSignature> root_;
    ComPtr<ID3D12Resource> upload_;
    std::byte* constants_ = nullptr;
    std::array<Frame, FrameCount> frames_;
    std::array<ComPtr<ID3D12PipelineState>, 3> pipelines_;
    std::array<HRESULT, 3> pipelineResult_{ E_NOTIMPL, E_PENDING, E_PENDING };
    std::vector<std::byte> vertex_;
    std::array<std::vector<std::byte>, 3> pixels_;
    std::unique_ptr<Surface> retiredSurfaces_;
    std::unique_ptr<Page> retiredPages_;
    Readback readback_;
    size_t nextSlot_ = 0;
    UINT64 lastUse_ = 0;
    HRESULT fatal_ = S_OK;
};

HRESULT Backend::Initialize(Bytecode vertex, const std::array<Bytecode, 3>& pixels) {
    if (!vertex.Valid() || !pixels[0].Valid()) return E_INVALIDARG;
    HRESULT hr = Gpu::Acquire(gpu_);
    if (FAILED(hr)) return hr;
    hr = CreateRootSignature();
    if (FAILED(hr)) return hr;
    hr = CreatePipeline(vertex, pixels[0], 0);
    if (FAILED(hr)) return hr;

    for (size_t variant = 1; variant < pixels.size(); ++variant) {
        if (!pixels[variant].Valid()) {
            if (pixels[variant].data || pixels[variant].bytes) return E_INVALIDARG;
            pipelineResult_[variant] = E_NOTIMPL;
            continue;
        }
        const auto* begin = static_cast<const std::byte*>(pixels[variant].data);
        pixels_[variant].assign(begin, begin + pixels[variant].bytes);
    }
    if (!pixels_[1].empty() || !pixels_[2].empty()) {
        const auto* begin = static_cast<const std::byte*>(vertex.data);
        vertex_.assign(begin, begin + vertex.bytes);
    }

    hr = gpu_->CreateBuffer(UploadBytes * FrameCount, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, upload_);
    if (FAILED(hr)) return hr;
    const D3D12_RANGE noReads{ 0, 0 };
    void* memory = nullptr;
    hr = upload_->Map(0, &noReads, &memory);
    if (FAILED(hr)) return hr;
    constants_ = static_cast<std::byte*>(memory);
    hr = gpu_->device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&frames_[0].allocator));
    if (FAILED(hr)) return hr;
    hr = gpu_->device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, frames_[0].allocator.Get(), nullptr,
        IID_PPV_ARGS(&list_));
    return FAILED(hr) ? hr : list_->Close();
}

HRESULT Backend::CreateRootSignature() noexcept {
    D3D12_ROOT_PARAMETER buffers[2]{};
    for (UINT index = 0; index < 2; ++index) {
        buffers[index].ParameterType = D3D12_ROOT_PARAMETER_TYPE_CBV;
        buffers[index].Descriptor.ShaderRegister = index;
        buffers[index].ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
    }
    D3D12_VERSIONED_ROOT_SIGNATURE_DESC description{};
    description.Version = D3D_ROOT_SIGNATURE_VERSION_1;
    description.Desc_1_0.NumParameters = 2;
    description.Desc_1_0.pParameters = buffers;
    ComPtr<ID3D12DeviceConfiguration> configuration;
    HRESULT hr = gpu_->device.As(&configuration);
    if (FAILED(hr)) return hr;
    ComPtr<ID3DBlob> blob;
    hr = configuration->SerializeVersionedRootSignature(&description, &blob, nullptr);
    if (FAILED(hr)) return hr;
    return gpu_->device->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(), IID_PPV_ARGS(&root_));
}

HRESULT Backend::CreatePipeline(Bytecode vertex, Bytecode pixel, size_t variant) noexcept {
    D3D12_GRAPHICS_PIPELINE_STATE_DESC description{};
    description.pRootSignature = root_.Get();
    description.VS = vertex.View();
    description.PS = pixel.View();
    auto& blend = description.BlendState.RenderTarget[0];
    blend.SrcBlend = blend.SrcBlendAlpha = D3D12_BLEND_ONE;
    blend.DestBlend = blend.DestBlendAlpha = D3D12_BLEND_ZERO;
    blend.BlendOp = blend.BlendOpAlpha = D3D12_BLEND_OP_ADD;
    blend.LogicOp = D3D12_LOGIC_OP_NOOP;
    blend.RenderTargetWriteMask = D3D12_COLOR_WRITE_ENABLE_ALL;
    description.SampleMask = UINT_MAX;
    description.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID;
    description.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
    description.RasterizerState.DepthClipEnable = TRUE;
    auto& depth = description.DepthStencilState;
    depth.DepthWriteMask = D3D12_DEPTH_WRITE_MASK_ZERO;
    depth.DepthFunc = D3D12_COMPARISON_FUNC_ALWAYS;
    depth.FrontFace = depth.BackFace = { D3D12_STENCIL_OP_KEEP, D3D12_STENCIL_OP_KEEP,
        D3D12_STENCIL_OP_KEEP, D3D12_COMPARISON_FUNC_ALWAYS };
    description.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    description.NumRenderTargets = 1;
    description.RTVFormats[0] = ColorFormat;
    description.SampleDesc.Count = 1;
    return gpu_->device->CreateGraphicsPipelineState(&description, IID_PPV_ARGS(&pipelines_[variant]));
}

HRESULT Backend::Pipeline(size_t variant) noexcept {
    if (pipelines_[variant]) return S_OK;
    if (pipelineResult_[variant] != E_PENDING) return pipelineResult_[variant];

    auto& pixel = pixels_[variant];
    HRESULT hr = CreatePipeline({ vertex_.data(), static_cast<int>(vertex_.size()) },
        { pixel.data(), static_cast<int>(pixel.size()) }, variant);
    pipelineResult_[variant] = hr == E_PENDING ? E_FAIL : hr;
    std::vector<std::byte>().swap(pixel);
    if (pixels_[1].empty() && pixels_[2].empty()) std::vector<std::byte>().swap(vertex_);
    return pipelineResult_[variant];
}

HRESULT Backend::CreateSurface(int width, int height, void** result, void** swapchain) {
    if (result) *result = nullptr;
    if (swapchain) *swapchain = nullptr;
    if (!result || !swapchain) return E_POINTER;
    if (!ValidSize(width, height)) return E_INVALIDARG;
    Collect(gpu_->Completed());
    auto surface = std::make_unique<Surface>();
    surface->owner = this;
    surface->width = width;
    surface->height = height;

    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Width = static_cast<UINT>(width);
    desc.Height = static_cast<UINT>(height);
    desc.Format = ColorFormat;
    desc.SampleDesc.Count = 1;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount = BackBufferCount;
    desc.Scaling = DXGI_SCALING_STRETCH;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
    desc.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;
    desc.Flags = DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
    ComPtr<IDXGISwapChain1> chain;
    HRESULT hr = gpu_->dxgi->CreateSwapChainForComposition(gpu_->queue.Get(), &desc, nullptr, &chain);
    if (FAILED(hr)) return hr;
    hr = chain.As(&surface->swap);
    if (FAILED(hr)) return hr;
    hr = surface->swap->SetMaximumFrameLatency(BackBufferCount - 1);
    if (FAILED(hr)) return hr;
    surface->latency.reset(surface->swap->GetFrameLatencyWaitableObject());
    if (!surface->latency) return E_FAIL;
    hr = gpu_->CreateRtvHeap(BackBufferCount, surface->rtvs);
    if (FAILED(hr)) return hr;

    auto handle = surface->rtvs->GetCPUDescriptorHandleForHeapStart();
    const UINT stride = gpu_->device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    for (UINT index = 0; index < BackBufferCount; ++index) {
        surface->handles[index] = handle;
        hr = surface->swap->GetBuffer(index, IID_PPV_ARGS(&surface->buffers[index]));
        if (FAILED(hr)) return hr;
        gpu_->device->CreateRenderTargetView(surface->buffers[index].Get(), nullptr, handle);
        handle.ptr += stride;
    }
    *swapchain = static_cast<IDXGISwapChain*>(surface->swap.Get());
    *result = surface.release();
    return S_OK;
}

HRESULT Backend::CreatePage(int width, int height, void** result) {
    if (!result) return E_POINTER;
    *result = nullptr;
    if (!ValidSize(width, height)) return E_INVALIDARG;
    Collect(gpu_->Completed());
    auto page = std::make_unique<Page>();
    page->owner = this;
    page->width = width;
    page->height = height;
    const auto heap = Heap(D3D12_HEAP_TYPE_DEFAULT);
    const auto desc = Texture(width, height, D3D12_RESOURCE_FLAG_NONE);
    HRESULT hr = gpu_->device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc,
        D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&page->texture));
    if (FAILED(hr)) return hr;
    *result = page.release();
    return S_OK;
}

HRESULT Backend::CanSubmit() const noexcept {
    if (FAILED(fatal_)) return fatal_;
    const UINT64 completed = gpu_->Completed();
    if (completed == RemovedFence) {
        HRESULT removed = gpu_->Lost();
        return FAILED(removed) ? removed : DXGI_ERROR_DEVICE_REMOVED;
    }
    for (const auto& frame : frames_) {
        if (frame.lastUse <= completed) return S_OK;
    }
    return DXGI_ERROR_WAS_STILL_DRAWING;
}

HRESULT Backend::AcquireFrame(size_t& slot, bool block) noexcept {
    for (;;) {
        if (FAILED(fatal_)) return fatal_;
        const UINT64 completed = gpu_->Completed();
        if (completed == RemovedFence) return CanSubmit();
        Collect(completed);
        UINT64 oldest = UINT64_MAX;
        for (size_t offset = 0; offset < FrameCount; ++offset) {
            size_t index = (nextSlot_ + offset) % FrameCount;
            if (frames_[index].lastUse <= completed) {
                slot = index;
                return S_OK;
            }
            if (frames_[index].lastUse < oldest) oldest = frames_[index].lastUse;
        }
        if (!block) return DXGI_ERROR_WAS_STILL_DRAWING;
        HRESULT hr = gpu_->Wait(oldest);
        if (FAILED(hr)) return hr;
    }
}

HRESULT Backend::Begin(size_t slot, ID3D12PipelineState* pipeline) noexcept {
    auto& frame = frames_[slot];
    if (!frame.allocator) {
        HRESULT hr = gpu_->device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&frame.allocator));
        if (FAILED(hr)) return hr;
    }
    HRESULT hr = frame.allocator->Reset();
    if (FAILED(hr)) return fatal_ = hr;
    hr = list_->Reset(frame.allocator.Get(), pipeline);
    return FAILED(hr) ? (fatal_ = hr) : S_OK;
}

HRESULT Backend::End(size_t slot, Surface* surface, Page* page) noexcept {
    HRESULT hr = list_->Close();
    if (FAILED(hr)) return fatal_ = hr;
    UINT64 value = 0;
    hr = gpu_->Submit(list_.Get(), surface ? surface->swap.Get() : nullptr, value);
    if (value != 0) {
        frames_[slot].lastUse = lastUse_ = value;
        if (surface) {
            surface->lastUse = value;
            // A rejected Present did not consume the latency credit.
            if (hr != DXGI_ERROR_WAS_STILL_DRAWING) surface->presentCredit = false;
        }
        if (page) page->lastUse = value;
        nextSlot_ = (slot + 1) % FrameCount;
    }
    return hr;
}

void Backend::Barrier(ID3D12Resource* resource, D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after) const noexcept {
    const auto barrier = Transition(resource, before, after);
    list_->ResourceBarrier(1, &barrier);
}

void Backend::DrawModel(D3D12_CPU_DESCRIPTOR_HANDLE rtv, int x, int y, int w, int h, size_t slot) const noexcept {
    const D3D12_VIEWPORT viewport{ static_cast<float>(x), static_cast<float>(y), static_cast<float>(w), static_cast<float>(h), 0, 1 };
    const D3D12_RECT scissor{ x, y, x + w, y + h };
    constexpr float transparent[4]{};
    auto address = upload_->GetGPUVirtualAddress() + slot * UploadBytes;
    list_->ClearRenderTargetView(rtv, transparent, 0, nullptr);
    list_->OMSetRenderTargets(1, &rtv, FALSE, nullptr);
    list_->RSSetViewports(1, &viewport);
    list_->RSSetScissorRects(1, &scissor);
    list_->SetGraphicsRootSignature(root_.Get());
    list_->SetGraphicsRootConstantBufferView(0, address);
    list_->SetGraphicsRootConstantBufferView(1, address + PrimitiveOffset);
    list_->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    list_->DrawInstanced(3, 1, 0, 0);
}

HRESULT Backend::Draw(Surface* surface, int width, int height, int x, int y, int w, int h,
    const void* uniforms, int uniformBytes, const void* primitives, int primitiveBytes, int variant,
    void* pixels, Page* page, int pageX, int pageY) noexcept {
    if (!ValidSize(width, height) || !ValidRect(width, height, x, y, w, h) || !uniforms || !primitives ||
        uniformBytes != (variant == 1 ? PreviewUniformBytes : UniformBytes) || primitiveBytes <= 0 || primitiveBytes > MaxPrimitives * PrimitiveBytes ||
        primitiveBytes % PrimitiveBytes != 0 || variant < 0 || static_cast<size_t>(variant) >= pipelines_.size())
        return E_INVALIDARG;
    if (surface ? (pixels || surface->owner != this || surface->width != width || surface->height != height) : (!pixels || page))
        return E_INVALIDARG;
    if (page && (page->owner != this || !ValidRect(page->width, page->height, pageX, pageY, w, h)))
        return E_INVALIDARG;

    size_t slot = 0;
    HRESULT hr = AcquireFrame(slot, !surface);
    if (FAILED(hr)) return hr;
    if (surface) hr = surface->CheckPresent();
    else hr = readback_.Prepare(*gpu_, width, height);
    if (FAILED(hr)) return hr;
    const auto variantIndex = static_cast<size_t>(variant);
    hr = Pipeline(variantIndex);
    if (FAILED(hr)) return hr;

    auto* constants = constants_ + slot * UploadBytes;
    std::memcpy(constants, uniforms, static_cast<size_t>(uniformBytes));
    std::memcpy(constants + PrimitiveOffset, primitives, static_cast<size_t>(primitiveBytes));
    std::memset(constants + PrimitiveOffset + primitiveBytes, 0, MaxPrimitives * PrimitiveBytes - primitiveBytes);
    hr = Begin(slot, pipelines_[variantIndex].Get());
    if (FAILED(hr)) return hr;

    const UINT index = surface ? surface->swap->GetCurrentBackBufferIndex() : 0;
    auto* target = surface ? surface->buffers[index].Get() : readback_.target.Get();
    const auto rtv = surface ? surface->handles[index] : readback_.rtv->GetCPUDescriptorHandleForHeapStart();
    const auto idleState = surface ? D3D12_RESOURCE_STATE_PRESENT : D3D12_RESOURCE_STATE_COMMON;
    Barrier(target, idleState, D3D12_RESOURCE_STATE_RENDER_TARGET);
    DrawModel(rtv, x, y, w, h, slot);

    if (page) {
        auto* storage = page->texture.Get();
        const auto area = CopyBox(x, y, w, h);
        const auto source = Location(target), destination = Location(storage);
        Barrier(target, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barrier(storage, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_DEST);
        list_->CopyTextureRegion(&destination, static_cast<UINT>(pageX), static_cast<UINT>(pageY), 0, &source, &area);
        Barrier(storage, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COMMON);
        Barrier(target, D3D12_RESOURCE_STATE_COPY_SOURCE, idleState);
    } else if (surface) {
        Barrier(target, D3D12_RESOURCE_STATE_RENDER_TARGET, idleState);
    } else {
        const auto source = Location(target), destination = Location(readback_.buffer.Get(), readback_.footprint);
        Barrier(target, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE);
        list_->CopyTextureRegion(&destination, 0, 0, 0, &source, nullptr);
        Barrier(target, D3D12_RESOURCE_STATE_COPY_SOURCE, idleState);
    }

    hr = End(slot, surface, page);
    if (surface) return hr;
    readback_.lastUse = frames_[slot].lastUse;
    return FAILED(hr) ? hr : readback_.CopyTo(*gpu_, pixels);
}

HRESULT Backend::Replay(Surface* surface, Page* page, int pageX, int pageY, int x, int y, int w, int h) noexcept {
    if (!surface || !page || surface->owner != this || page->owner != this ||
        !ValidRect(surface->width, surface->height, x, y, w, h) || !ValidRect(page->width, page->height, pageX, pageY, w, h))
        return E_INVALIDARG;
    size_t slot = 0;
    HRESULT hr = AcquireFrame(slot, false);
    if (FAILED(hr)) return hr;
    hr = surface->CheckPresent();
    if (FAILED(hr)) return hr;
    hr = Begin(slot, nullptr);
    if (FAILED(hr)) return hr;

    UINT index = surface->swap->GetCurrentBackBufferIndex();
    auto* target = surface->buffers[index].Get();
    auto* storage = page->texture.Get();
    const auto source = Location(storage), destination = Location(target);
    const auto area = CopyBox(pageX, pageY, w, h);
    constexpr float transparent[4]{};
    Barrier(target, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
    list_->ClearRenderTargetView(surface->handles[index], transparent, 0, nullptr);
    Barrier(target, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_DEST);
    Barrier(storage, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_COPY_SOURCE);
    list_->CopyTextureRegion(&destination, static_cast<UINT>(x), static_cast<UINT>(y), 0, &source, &area);
    Barrier(storage, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COMMON);
    Barrier(target, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PRESENT);
    return End(slot, surface, page);
}

HRESULT Backend::Upload(Surface* surface, const void* pixels) noexcept {
    if (!surface || surface->owner != this || !pixels) return E_INVALIDARG;
    size_t slot = 0;
    HRESULT hr = AcquireFrame(slot, false);
    if (FAILED(hr)) return hr;
    hr = surface->CheckPresent();
    if (FAILED(hr)) return hr;

    auto& frame = frames_[slot];
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
    UINT64 bytes = 0;
    const auto desc = surface->buffers[0]->GetDesc();
    gpu_->device->GetCopyableFootprints(&desc, 0, 1, 0, &footprint, nullptr, nullptr, &bytes);
    if (frame.effectCapacity < bytes) {
        hr = gpu_->CreateBuffer(bytes, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, frame.effectUpload);
        if (FAILED(hr)) return hr;
        frame.effectCapacity = bytes;
    }
    void* memory = nullptr;
    constexpr D3D12_RANGE noReads{ 0, 0 };
    hr = frame.effectUpload->Map(0, &noReads, &memory);
    if (FAILED(hr)) return hr;
    const auto* sourceRows = static_cast<const std::byte*>(pixels);
    auto* destinationRows = static_cast<std::byte*>(memory) + footprint.Offset;
    const size_t stride = static_cast<size_t>(surface->width) * 4;
    for (int row = 0; row < surface->height; ++row)
        std::memcpy(destinationRows + static_cast<size_t>(row) * footprint.Footprint.RowPitch, sourceRows + row * stride, stride);
    frame.effectUpload->Unmap(0, nullptr);

    hr = Begin(slot, nullptr);
    if (FAILED(hr)) return hr;
    auto* target = surface->buffers[surface->swap->GetCurrentBackBufferIndex()].Get();
    const auto source = Location(frame.effectUpload.Get(), footprint), destination = Location(target);
    Barrier(target, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_COPY_DEST);
    list_->CopyTextureRegion(&destination, 0, 0, 0, &source, nullptr);
    Barrier(target, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PRESENT);
    return End(slot, surface);
}

template <typename Resource>
void CollectRetired(std::unique_ptr<Resource>& first, UINT64 completed) noexcept {
    auto* link = &first;
    while (*link) {
        if ((*link)->lastUse <= completed) {
            auto retired = std::move(*link);
            *link = std::move(retired->next);
        } else {
            link = &(*link)->next;
        }
    }
}

void Backend::Collect(UINT64 completed) noexcept {
    CollectRetired(retiredSurfaces_, completed);
    CollectRetired(retiredPages_, completed);
}

void Backend::Retire(std::unique_ptr<Surface> surface) noexcept {
    UINT64 completed = gpu_->Completed();
    Collect(completed);
    if (surface->lastUse <= completed) return;
    surface->next = std::move(retiredSurfaces_);
    retiredSurfaces_ = std::move(surface);
}

void Backend::Retire(std::unique_ptr<Page> page) noexcept {
    UINT64 completed = gpu_->Completed();
    Collect(completed);
    if (page->lastUse <= completed) return;
    page->next = std::move(retiredPages_);
    retiredPages_ = std::move(page);
}

HRESULT Backend::Runtime(int* sdk, int* shaderModel) const noexcept {
    if (!sdk || !shaderModel) return E_POINTER;
    *sdk = static_cast<int>(gpu_->sdk);
    *shaderModel = static_cast<int>(gpu_->shaderModel);
    return S_OK;
}

Backend::~Backend() noexcept {
    if (gpu_) static_cast<void>(gpu_->Wait(lastUse_));
    Collect(RemovedFence);
    if (constants_) upload_->Unmap(0, nullptr);
}
}

extern "C" __declspec(dllexport) HRESULT CatCreateV2(const void* vs, int vsLen, const void* ps, int psLen,
    const void* preview, int previewLen, const void* motion, int motionLen, void** instance) noexcept {
    if (!instance) return E_POINTER;
    *instance = nullptr;
    try {
        auto backend = std::make_unique<Backend>();
        const std::array<Bytecode, 3> pixels{ Bytecode{ ps, psLen }, { preview, previewLen }, { motion, motionLen } };
        HRESULT hr = backend->Initialize({ vs, vsLen }, pixels);
        if (FAILED(hr)) return hr;
        *instance = backend.release();
        return S_OK;
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    } catch (...) {
        return E_FAIL;
    }
}

extern "C" __declspec(dllexport) HRESULT CatGetRuntime(void* instance, int* sdk, int* shaderModel) noexcept {
    if (!instance) return E_POINTER;
    return static_cast<Backend*>(instance)->Runtime(sdk, shaderModel);
}

extern "C" __declspec(dllexport) void CatDestroy(void* instance) noexcept {
    delete static_cast<Backend*>(instance);
}

extern "C" __declspec(dllexport) HRESULT CatCreateSurface(void* instance, int width, int height,
    void** surface, void** swapchain) noexcept {
    if (!instance) return E_POINTER;
    try {
        return static_cast<Backend*>(instance)->CreateSurface(width, height, surface, swapchain);
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    } catch (...) {
        return E_FAIL;
    }
}

extern "C" __declspec(dllexport) void CatDestroySurface(void* surface) noexcept {
    auto* target = static_cast<Surface*>(surface);
    if (target) target->owner->Retire(std::unique_ptr<Surface>(target));
}

extern "C" __declspec(dllexport) HRESULT CatCanSubmit(void* instance) noexcept {
    if (!instance) return E_POINTER;
    return static_cast<Backend*>(instance)->CanSubmit();
}

extern "C" __declspec(dllexport) HRESULT CatDraw(void* instance, void* surface, int width, int height,
    int x, int y, int w, int h, const void* u, int uBytes, const void* prim, int primBytes, int variant,
    void* bitmapPixels, void* page, int pageX, int pageY) noexcept {
    if (!instance) return E_POINTER;
    return static_cast<Backend*>(instance)->Draw(static_cast<Surface*>(surface), width, height, x, y, w, h,
        u, uBytes, prim, primBytes, variant, bitmapPixels, static_cast<Page*>(page), pageX, pageY);
}

extern "C" __declspec(dllexport) HRESULT CatCreatePage(void* instance, int width, int height, void** page) noexcept {
    if (!instance) return E_POINTER;
    try {
        return static_cast<Backend*>(instance)->CreatePage(width, height, page);
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    } catch (...) {
        return E_FAIL;
    }
}

extern "C" __declspec(dllexport) void CatDestroyPage(void* page) noexcept {
    auto* storage = static_cast<Page*>(page);
    if (storage) storage->owner->Retire(std::unique_ptr<Page>(storage));
}

extern "C" __declspec(dllexport) HRESULT CatReplay(void* instance, void* surface, void* page,
    int pageX, int pageY, int x, int y, int w, int h) noexcept {
    if (!instance) return E_POINTER;
    return static_cast<Backend*>(instance)->Replay(static_cast<Surface*>(surface), static_cast<Page*>(page), pageX, pageY, x, y, w, h);
}

extern "C" __declspec(dllexport) HRESULT CatUpload(void* instance, void* surface, const void* pixels) noexcept {
    if (!instance) return E_POINTER;
    return static_cast<Backend*>(instance)->Upload(static_cast<Surface*>(surface), pixels);
}
