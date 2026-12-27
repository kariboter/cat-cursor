#pragma once

// Reuse the target only after its fence has completed. Copy rows without GPU pitch padding.
struct Readback {
    [[nodiscard]] HRESULT Prepare(Gpu& gpu, int w, int h) noexcept;
    [[nodiscard]] HRESULT CopyTo(Gpu& gpu, void* pixels) noexcept;

    int width = 0;
    int height = 0;
    ComPtr<ID3D12Resource> target;
    ComPtr<ID3D12Resource> buffer;
    ComPtr<ID3D12DescriptorHeap> rtv;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
    UINT64 bytes = 0;
    UINT64 lastUse = 0;
};

HRESULT Readback::Prepare(Gpu& gpu, int w, int h) noexcept {
    HRESULT hr = gpu.Wait(lastUse);
    if (FAILED(hr)) return hr;
    if (width == w && height == h) return S_OK;

    Readback result;
    result.width = w;
    result.height = h;
    const auto heap = Heap(D3D12_HEAP_TYPE_DEFAULT);
    const auto desc = Texture(w, h, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
    hr = gpu.device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc,
        D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&result.target));
    if (FAILED(hr)) return hr;
    gpu.device->GetCopyableFootprints(&desc, 0, 1, 0, &result.footprint, nullptr, nullptr, &result.bytes);
    hr = gpu.CreateBuffer(result.bytes, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, result.buffer);
    if (FAILED(hr)) return hr;
    hr = gpu.CreateRtvHeap(1, result.rtv);
    if (FAILED(hr)) return hr;
    gpu.device->CreateRenderTargetView(result.target.Get(), nullptr, result.rtv->GetCPUDescriptorHandleForHeapStart());
    *this = std::move(result);
    return S_OK;
}

HRESULT Readback::CopyTo(Gpu& gpu, void* pixels) noexcept {
    HRESULT hr = gpu.Wait(lastUse);
    if (FAILED(hr)) return hr;
    void* data = nullptr;
    const D3D12_RANGE range{ 0, static_cast<SIZE_T>(bytes) };
    hr = buffer->Map(0, &range, &data);
    if (FAILED(hr)) return hr;
    const auto* rows = static_cast<const std::byte*>(data) + footprint.Offset;
    auto* out = static_cast<std::byte*>(pixels);
    const auto stride = static_cast<size_t>(width) * 4;
    const auto pitch = footprint.Footprint.RowPitch;
    for (int row = 0; row < height; ++row)
        std::memcpy(out + row * stride, rows + static_cast<size_t>(row) * pitch, stride);
    constexpr D3D12_RANGE noWrites{ 0, 0 };
    buffer->Unmap(0, &noWrites);
    return S_OK;
}
