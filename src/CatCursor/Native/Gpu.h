#pragma once

// Internal to the D3D12 translation unit. Owns the device, queue and fence.
[[nodiscard]] HRESULT AgilityFactory(ComPtr<ID3D12DeviceFactory>& factory) noexcept {
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(nullptr, path, ARRAYSIZE(path));
    if (length == 0) return HRESULT_FROM_WIN32(GetLastError());
    if (length >= ARRAYSIZE(path)) return HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE);
    while (length != 0 && path[length - 1] != L'\\') --length;
    constexpr wchar_t folder[] = L"D3D12\\";
    if (length == 0 || length + ARRAYSIZE(folder) > ARRAYSIZE(path))
        return HRESULT_FROM_WIN32(ERROR_BAD_PATHNAME);
    std::memcpy(path + length, folder, sizeof(folder));

    char sdkPath[32768];
    BOOL lossy = FALSE;
    UINT codePage = GetACP();
    if (WideCharToMultiByte(codePage, codePage == CP_UTF8 ? WC_ERR_INVALID_CHARS : WC_NO_BEST_FIT_CHARS,
        path, -1, sdkPath, ARRAYSIZE(sdkPath), nullptr, codePage == CP_UTF8 ? nullptr : &lossy) == 0)
        return HRESULT_FROM_WIN32(GetLastError());
    if (lossy) return HRESULT_FROM_WIN32(ERROR_NO_UNICODE_TRANSLATION);

    ComPtr<ID3D12SDKConfiguration1> configuration;
    HRESULT hr = D3D12GetInterface(CLSID_D3D12SDKConfiguration, IID_PPV_ARGS(&configuration));
    if (FAILED(hr)) return hr;
    hr = configuration->CreateDeviceFactory(AgilityVersion, sdkPath, IID_PPV_ARGS(&factory));
    if (FAILED(hr)) return hr;
    return factory->SetFlags(D3D12_DEVICE_FACTORY_FLAG_ALLOW_RETURNING_EXISTING_DEVICE);
}

// Across all renderers, command lists and presents are ordered on one direct queue.
class Gpu final {
public:
    [[nodiscard]] static HRESULT Acquire(std::shared_ptr<Gpu>& result);
    [[nodiscard]] HRESULT Submit(ID3D12GraphicsCommandList* list, IDXGISwapChain3* swap, UINT64& value) noexcept;
    [[nodiscard]] HRESULT Wait(UINT64 value) const noexcept;
    [[nodiscard]] HRESULT Lost() const noexcept;
    [[nodiscard]] UINT64 Completed() const noexcept { return fence->GetCompletedValue(); }

    [[nodiscard]] HRESULT CreateBuffer(UINT64 bytes, D3D12_HEAP_TYPE type, D3D12_RESOURCE_STATES state,
        ComPtr<ID3D12Resource>& buffer) noexcept;
    [[nodiscard]] HRESULT CreateRtvHeap(UINT count, ComPtr<ID3D12DescriptorHeap>& heap) noexcept;

    ComPtr<IDXGIFactory4> dxgi;
    ComPtr<ID3D12Device5> device;
    ComPtr<ID3D12CommandQueue> queue;
    UINT sdk = 0;
    UINT shaderModel = 0;

private:
    [[nodiscard]] HRESULT Initialize() noexcept;

    ComPtr<ID3D12Fence> fence;
    std::mutex submission;
    std::atomic<HRESULT> fatal{ S_OK };
    UINT64 lastSignal = 0;
};

HRESULT Gpu::Acquire(std::shared_ptr<Gpu>& result) {
    static std::mutex gate;
    static std::weak_ptr<Gpu> current;
    std::lock_guard lock(gate);
    auto gpu = current.lock();
    if (!gpu || FAILED(gpu->Lost())) {
        gpu = std::make_shared<Gpu>();
        HRESULT hr = gpu->Initialize();
        if (FAILED(hr)) return hr;
        current = gpu;
    }
    result = std::move(gpu);
    return S_OK;
}

HRESULT Gpu::Initialize() noexcept {
    HRESULT hr = CreateDXGIFactory2(0, IID_PPV_ARGS(&dxgi));
    if (FAILED(hr)) return hr;
    ComPtr<IDXGIAdapter1> adapter;
    hr = dxgi->EnumAdapters1(0, &adapter);
    if (FAILED(hr)) return hr;
    DXGI_ADAPTER_DESC1 desc{};
    hr = adapter->GetDesc1(&desc);
    if (FAILED(hr)) return hr;
    if ((desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0) return DXGI_ERROR_UNSUPPORTED;

    ComPtr<ID3D12DeviceFactory> factory;
    hr = AgilityFactory(factory);
    if (FAILED(hr)) return hr;
    hr = factory->CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_12_0, IID_PPV_ARGS(&device));
    if (FAILED(hr)) return hr;
    ComPtr<ID3D12DeviceConfiguration> configuration;
    hr = device.As(&configuration);
    if (FAILED(hr)) return hr;
    sdk = configuration->GetDesc().SDKVersion;
    if (sdk < AgilityVersion) return DXGI_ERROR_UNSUPPORTED;

    D3D12_FEATURE_DATA_SHADER_MODEL model{ HighestShaderModel };
    hr = device->CheckFeatureSupport(D3D12_FEATURE_SHADER_MODEL, &model, sizeof(model));
    if (FAILED(hr)) return hr;
    shaderModel = static_cast<UINT>(model.HighestShaderModel);
    if (shaderModel < 0x67) return DXGI_ERROR_UNSUPPORTED;

    D3D12_COMMAND_QUEUE_DESC descQueue{};
    descQueue.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    hr = device->CreateCommandQueue(&descQueue, IID_PPV_ARGS(&queue));
    if (FAILED(hr)) return hr;
    return device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence));
}

HRESULT Gpu::Lost() const noexcept {
    HRESULT result = fatal.load();
    return FAILED(result) ? result : device->GetDeviceRemovedReason();
}

HRESULT Gpu::Submit(ID3D12GraphicsCommandList* list, IDXGISwapChain3* swap, UINT64& value) noexcept {
    std::lock_guard lock(submission);
    value = 0;
    HRESULT state = fatal.load();
    if (FAILED(state)) return state;
    ID3D12CommandList* lists[] = { list };
    queue->ExecuteCommandLists(1, lists);
    HRESULT present = swap ? swap->Present(0, DXGI_PRESENT_DO_NOT_WAIT) : S_OK;
    value = ++lastSignal;
    HRESULT hr = queue->Signal(fence.Get(), value);
    if (FAILED(hr)) {
        fatal.store(hr);
        // The submitted work no longer has a usable lifetime fence.
        device->RemoveDevice();
        return hr;
    }
    return SUCCEEDED(present) && present != S_OK ? DXGI_ERROR_WAS_STILL_DRAWING : present;
}

HRESULT Gpu::Wait(UINT64 value) const noexcept {
    if (value == 0) return S_OK;
    const UINT64 completed = Completed();
    if (completed == RemovedFence) {
        const HRESULT removed = Lost();
        return FAILED(removed) ? removed : DXGI_ERROR_DEVICE_REMOVED;
    }
    if (completed >= value) return S_OK;
    Win32Handle event(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    const bool armed = event && SUCCEEDED(fence->SetEventOnCompletion(value, event.get()));
    for (;;) {
        const UINT64 progress = Completed();
        if (progress != RemovedFence && progress >= value) return S_OK;
        const HRESULT removed = Lost();
        if (FAILED(removed)) return removed;
        if (progress == RemovedFence) return DXGI_ERROR_DEVICE_REMOVED;
        if (armed) {
            if (WaitForSingleObject(event.get(), 50) == WAIT_FAILED) Sleep(1);
        } else {
            Sleep(1);
        }
    }
}

HRESULT Gpu::CreateBuffer(UINT64 bytes, D3D12_HEAP_TYPE type, D3D12_RESOURCE_STATES state,
    ComPtr<ID3D12Resource>& buffer) noexcept {
    auto heap = Heap(type);
    D3D12_RESOURCE_DESC desc{};
    desc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    desc.Width = bytes;
    desc.Height = desc.DepthOrArraySize = desc.MipLevels = 1;
    desc.SampleDesc.Count = 1;
    desc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ComPtr<ID3D12Resource> result;
    HRESULT hr = device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, state, nullptr,
        IID_PPV_ARGS(&result));
    if (SUCCEEDED(hr)) buffer = std::move(result);
    return hr;
}

HRESULT Gpu::CreateRtvHeap(UINT count, ComPtr<ID3D12DescriptorHeap>& heap) noexcept {
    D3D12_DESCRIPTOR_HEAP_DESC desc{};
    desc.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    desc.NumDescriptors = count;
    return device->CreateDescriptorHeap(&desc, IID_PPV_ARGS(&heap));
}
