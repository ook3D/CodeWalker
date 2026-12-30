// Flat C exports over the AMD FSR SDK, so the D3D11 renderer can call FSR Upscaling through P/Invoke.
// AMD only makes FSR for D3D12 and Vulkan, so it runs on a D3D12 device of its own on the same GPU. The two devices share
// the textures and a fence: the GPU does all the waiting, and nothing is copied through the CPU.
#include <d3d11_4.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <windows.h>
#include <wrl/client.h>
#include <new>
#include <string>
#include "sdk/api/include/ffx_api_loader.h"
#include "sdk/api/include/dx12/ffx_api_dx12.h"
#include "sdk/upscalers/include/ffx_upscale.h"

using Microsoft::WRL::ComPtr;

#define FSR_API extern "C" __declspec(dllexport)

static const unsigned int SmallestRenderSize = 32; // the SDK can't make its smaller textures for a size of 1
static const int FrameCount = 3; // the SDK keeps descriptors and constants for this many frames on the GPU

struct FsrFrame
{
    ComPtr<ID3D12CommandAllocator> Allocator;
    UINT64 FenceValue = 0; // reached when the GPU has finished with it
};

struct Fsr
{
    HMODULE Library = nullptr;
    ffxFunctions Api = {};

    ComPtr<ID3D11Device5> Device11;
    ComPtr<ID3D11Fence> Fence11;
    ComPtr<ID3D12Device> Device12;
    ComPtr<ID3D12CommandQueue> Queue;
    ComPtr<ID3D12GraphicsCommandList> List;
    ComPtr<ID3D12Fence> Fence12; // the same fence as Fence11
    HANDLE FenceEvent = nullptr;
    UINT64 FenceValue = 0;
    FsrFrame Frames[FrameCount];
    int FrameIndex = 0;

    ffxContext Context = nullptr;
    FfxApiDimensions2D RenderSize = {};
    FfxApiDimensions2D OutputSize = {};
    ComPtr<ID3D11Texture2D> Colour11; // copies of the inputs that can't be shared
    ComPtr<ID3D11Texture2D> Depth11;
    ComPtr<ID3D12Resource> Colour12;
    ComPtr<ID3D12Resource> Depth12;
    ComPtr<ID3D12Resource> Motion12;
    ComPtr<ID3D12Resource> Output12;
    char Version[32] = {};
};

// The SDK can throw, eg when it fails to make a resource, and that must not reach the .NET code.
template <typename Call> static ffxReturnCode_t Guarded(Call call)
{
    try
    {
        return call();
    }
    catch (...)
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
}

// The part that calls the SDK, which only needs D3D12

static bool LoadApi(Fsr* fsr)
{
    // only from this DLL's own folder, never from the search path
    HMODULE module = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&LoadApi), &module))
    {
        return false;
    }
    std::wstring path(32768, L'\0');
    path.resize(GetModuleFileNameW(module, &path[0], (DWORD)path.size()));
    path.resize(path.find_last_of(L'\\') + 1);
    path += L"amd_fidelityfx_loader_dx12.dll";
    fsr->Library = LoadLibraryExW(path.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (fsr->Library == nullptr)
    {
        return false;
    }
    ffxLoadFunctions(&fsr->Api, fsr->Library);
    return (fsr->Api.CreateContext != nullptr) && (fsr->Api.DestroyContext != nullptr)
        && (fsr->Api.Query != nullptr) && (fsr->Api.Dispatch != nullptr);
}

FSR_API int FsrGetRenderSize(Fsr* fsr, unsigned int quality, unsigned int width, unsigned int height, unsigned int* renderWidth, unsigned int* renderHeight)
{
    *renderWidth = 0;
    *renderHeight = 0;
    ffxCreateBackendDX12Desc backend = {};
    backend.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
    backend.device = fsr->Device12.Get();
    ffxQueryDescUpscaleGetRenderResolutionFromQualityMode query = {};
    query.header.type = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETRENDERRESOLUTIONFROMQUALITYMODE;
    query.header.pNext = &backend.header;
    query.displayWidth = width;
    query.displayHeight = height;
    query.qualityMode = quality;
    query.pOutRenderWidth = renderWidth;
    query.pOutRenderHeight = renderHeight;
    ffxReturnCode_t result = Guarded([&] { return fsr->Api.Query(nullptr, &query.header); });
    if ((result == FFX_API_RETURN_OK) && ((*renderWidth < SmallestRenderSize) || (*renderHeight < SmallestRenderSize)))
    {
        return FFX_API_RETURN_ERROR_PARAMETER;
    }
    return (int)result;
}

static ffxReturnCode_t CreateContext(Fsr* fsr, unsigned int renderWidth, unsigned int renderHeight, unsigned int width, unsigned int height)
{
    ffxCreateBackendDX12Desc backend = {};
    backend.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
    backend.device = fsr->Device12.Get();
    ffxCreateContextDescUpscaleVersion version = {};
    version.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE_VERSION;
    version.header.pNext = &backend.header;
    version.version = FFX_UPSCALER_VERSION;
    ffxCreateContextDescUpscale desc = {};
    desc.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE;
    desc.header.pNext = &version.header;
    desc.flags = FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE | FFX_UPSCALE_ENABLE_DEPTH_INVERTED | FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
    desc.maxRenderSize = { renderWidth, renderHeight };
    desc.maxUpscaleSize = { width, height };
    ffxReturnCode_t result = Guarded([&] { return fsr->Api.CreateContext(&fsr->Context, &desc.header, nullptr); });
    if (result != FFX_API_RETURN_OK)
    {
        fsr->Context = nullptr;
        return result;
    }
    fsr->RenderSize = desc.maxRenderSize;
    fsr->OutputSize = desc.maxUpscaleSize;

    ffxQueryGetProviderVersion query = {};
    query.header.type = FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION;
    if ((Guarded([&] { return fsr->Api.Query(&fsr->Context, &query.header); }) == FFX_API_RETURN_OK) && (query.versionName != nullptr))
    {
        strncpy_s(fsr->Version, query.versionName, _TRUNCATE);
    }
    return FFX_API_RETURN_OK;
}

// The version in use for the current feature, as the SDK picks the best one for the GPU. Empty without a feature.
FSR_API void FsrGetVersion(Fsr* fsr, char* version, int size)
{
    strncpy_s(version, size, fsr->Version, _TRUNCATE);
}

static void Transition(ID3D12GraphicsCommandList* list, ID3D12Resource* const (&resources)[4], bool begin)
{
    D3D12_RESOURCE_BARRIER barriers[4] = {};
    for (int i = 0; i < 4; i++)
    {
        D3D12_RESOURCE_STATES state = (i == 3) ? D3D12_RESOURCE_STATE_UNORDERED_ACCESS : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        barriers[i].Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barriers[i].Transition.pResource = resources[i];
        barriers[i].Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        barriers[i].Transition.StateBefore = begin ? D3D12_RESOURCE_STATE_COMMON : state; // shared textures change hands in COMMON
        barriers[i].Transition.StateAfter = begin ? state : D3D12_RESOURCE_STATE_COMMON;
    }
    list->ResourceBarrier(4, barriers);
}

// Records the upscaling into the command list.
static ffxReturnCode_t Dispatch(Fsr* fsr, float jitterX, float jitterY, int reset, float frameMilliseconds, float nearPlane, float farPlane,
    float verticalFov)
{
    ID3D12Resource* const resources[4] = { fsr->Colour12.Get(), fsr->Depth12.Get(), fsr->Motion12.Get(), fsr->Output12.Get() };
    Transition(fsr->List.Get(), resources, true);

    ffxDispatchDescUpscale desc = {};
    desc.header.type = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
    desc.commandList = fsr->List.Get();
    desc.color = ffxApiGetResourceDX12(resources[0], FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.depth = ffxApiGetResourceDX12(resources[1], FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.motionVectors = ffxApiGetResourceDX12(resources[2], FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.output = ffxApiGetResourceDX12(resources[3], FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
    desc.jitterOffset = { jitterX, jitterY };
    desc.motionVectorScale = { 1.0f, 1.0f }; // they are in render pixels already
    desc.renderSize = fsr->RenderSize;
    desc.upscaleSize = fsr->OutputSize;
    desc.frameTimeDelta = frameMilliseconds;
    desc.preExposure = 1.0f;
    desc.reset = (reset != 0);
    desc.cameraNear = nearPlane;
    desc.cameraFar = farPlane;
    desc.cameraFovAngleVertical = verticalFov;
    desc.viewSpaceToMetersFactor = 1.0f;
    ffxReturnCode_t result = Guarded([&] { return fsr->Api.Dispatch(&fsr->Context, &desc.header); });

    Transition(fsr->List.Get(), resources, false);
    return result;
}

// The part that shares the frame between D3D11 and D3D12

static bool WaitForFence(Fsr* fsr, UINT64 value)
{
    if (fsr->Fence12->GetCompletedValue() >= value)
    {
        return true; // also when the device was removed, as that completes every value
    }
    if (FAILED(fsr->Fence12->SetEventOnCompletion(value, fsr->FenceEvent)))
    {
        return false;
    }
    return WaitForSingleObject(fsr->FenceEvent, 5000) == WAIT_OBJECT_0;
}

static HRESULT OpenShared(Fsr* fsr, ID3D11Texture2D* texture, ComPtr<ID3D12Resource>& result)
{
    ComPtr<IDXGIResource1> resource;
    HRESULT hr = texture->QueryInterface(IID_PPV_ARGS(&resource));
    if (FAILED(hr))
    {
        return hr;
    }
    HANDLE handle = nullptr;
    hr = resource->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, nullptr, &handle);
    if (FAILED(hr))
    {
        return hr;
    }
    hr = fsr->Device12->OpenSharedHandle(handle, IID_PPV_ARGS(&result));
    CloseHandle(handle);
    return hr;
}

static HRESULT CreateShareable(Fsr* fsr, UINT width, UINT height, DXGI_FORMAT format, UINT bindFlags, ComPtr<ID3D11Texture2D>& texture)
{
    D3D11_TEXTURE2D_DESC desc = {};
    desc.Width = width;
    desc.Height = height;
    desc.MipLevels = 1;
    desc.ArraySize = 1;
    desc.Format = format;
    desc.SampleDesc.Count = 1;
    desc.Usage = D3D11_USAGE_DEFAULT;
    desc.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET | bindFlags;
    desc.MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
    return fsr->Device11->CreateTexture2D(&desc, nullptr, &texture);
}

static HRESULT CreateDevice(Fsr* fsr, ID3D11Device* device)
{
    HRESULT hr = device->QueryInterface(IID_PPV_ARGS(&fsr->Device11)); // Windows 10 1703
    if (FAILED(hr))
    {
        return hr;
    }
    ComPtr<IDXGIDevice> dxgi;
    hr = device->QueryInterface(IID_PPV_ARGS(&dxgi));
    if (FAILED(hr))
    {
        return hr;
    }
    ComPtr<IDXGIAdapter> adapter;
    hr = dxgi->GetAdapter(&adapter);
    if (FAILED(hr))
    {
        return hr;
    }
    hr = D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&fsr->Device12));
    if (FAILED(hr))
    {
        return hr;
    }

    D3D12_COMMAND_QUEUE_DESC queue = {};
    queue.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    hr = fsr->Device12->CreateCommandQueue(&queue, IID_PPV_ARGS(&fsr->Queue));
    if (FAILED(hr))
    {
        return hr;
    }
    for (FsrFrame& frame : fsr->Frames)
    {
        hr = fsr->Device12->CreateCommandAllocator(queue.Type, IID_PPV_ARGS(&frame.Allocator));
        if (FAILED(hr))
        {
            return hr;
        }
    }
    hr = fsr->Device12->CreateCommandList(0, queue.Type, fsr->Frames[0].Allocator.Get(), nullptr, IID_PPV_ARGS(&fsr->List));
    if (FAILED(hr))
    {
        return hr;
    }
    hr = fsr->List->Close();
    if (FAILED(hr))
    {
        return hr;
    }

    // D3D12 owns the fence, so losing that device releases a D3D11 context waiting for it
    hr = fsr->Device12->CreateFence(0, D3D12_FENCE_FLAG_SHARED, IID_PPV_ARGS(&fsr->Fence12));
    if (FAILED(hr))
    {
        return hr;
    }
    HANDLE handle = nullptr;
    hr = fsr->Device12->CreateSharedHandle(fsr->Fence12.Get(), nullptr, GENERIC_ALL, nullptr, &handle);
    if (FAILED(hr))
    {
        return hr;
    }
    hr = fsr->Device11->OpenSharedFence(handle, IID_PPV_ARGS(&fsr->Fence11));
    CloseHandle(handle);
    if (FAILED(hr))
    {
        return hr;
    }
    fsr->FenceEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    return (fsr->FenceEvent != nullptr) ? S_OK : E_FAIL;
}

FSR_API void FsrReleaseFeature(Fsr* fsr)
{
    if (fsr->Fence12 != nullptr)
    {
        WaitForFence(fsr, fsr->FenceValue);
    }
    if (fsr->Context != nullptr)
    {
        Guarded([&] { return fsr->Api.DestroyContext(&fsr->Context, nullptr); });
        fsr->Context = nullptr;
    }
    fsr->Colour11.Reset();
    fsr->Depth11.Reset();
    fsr->Colour12.Reset();
    fsr->Depth12.Reset();
    fsr->Motion12.Reset();
    fsr->Output12.Reset();
    fsr->Version[0] = 0;
}

FSR_API void FsrDestroy(Fsr* fsr)
{
    FsrReleaseFeature(fsr);
    if (fsr->FenceEvent != nullptr)
    {
        CloseHandle(fsr->FenceEvent);
    }
    HMODULE library = fsr->Library;
    delete fsr;
    if (library != nullptr)
    {
        FreeLibrary(library);
    }
}

// The motion and output textures have to be shareable, and stay in use until FsrReleaseFeature.
FSR_API int FsrCreateFeature(Fsr* fsr, unsigned int renderWidth, unsigned int renderHeight, unsigned int width, unsigned int height,
    ID3D11Texture2D* motion, ID3D11Texture2D* output)
{
    if (FAILED(CreateShareable(fsr, renderWidth, renderHeight, DXGI_FORMAT_R16G16B16A16_FLOAT, 0, fsr->Colour11))
        || FAILED(CreateShareable(fsr, renderWidth, renderHeight, DXGI_FORMAT_R32_FLOAT, 0, fsr->Depth11))
        || FAILED(OpenShared(fsr, fsr->Colour11.Get(), fsr->Colour12))
        || FAILED(OpenShared(fsr, fsr->Depth11.Get(), fsr->Depth12))
        || FAILED(OpenShared(fsr, motion, fsr->Motion12))
        || FAILED(OpenShared(fsr, output, fsr->Output12)))
    {
        FsrReleaseFeature(fsr);
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    ffxReturnCode_t result = CreateContext(fsr, renderWidth, renderHeight, width, height);
    if (result != FFX_API_RETURN_OK)
    {
        FsrReleaseFeature(fsr);
    }
    return (int)result;
}

// A small trial run of what every later start does, as only that shows whether the driver can share textures and has all that
// the shaders need.
static bool TryFeature(Fsr* fsr)
{
    ComPtr<ID3D11Texture2D> motion;
    ComPtr<ID3D11Texture2D> output;
    unsigned int width = 0;
    unsigned int height = 0;
    if ((FsrGetRenderSize(fsr, FFX_UPSCALE_QUALITY_MODE_QUALITY, 384, 216, &width, &height) != FFX_API_RETURN_OK)
        || FAILED(CreateShareable(fsr, width, height, DXGI_FORMAT_R16G16_FLOAT, 0, motion))
        || FAILED(CreateShareable(fsr, 384, 216, DXGI_FORMAT_R16G16B16A16_FLOAT, D3D11_BIND_UNORDERED_ACCESS, output))
        || (FsrCreateFeature(fsr, width, height, 384, 216, motion.Get(), output.Get()) != FFX_API_RETURN_OK))
    {
        return false;
    }
    FsrReleaseFeature(fsr);
    return true;
}

// Returns null when FSR can't be used on this device.
FSR_API Fsr* FsrCreate(ID3D11Device* device)
{
    Fsr* fsr = new (std::nothrow) Fsr();
    if (fsr == nullptr)
    {
        return nullptr;
    }
    if (!LoadApi(fsr) || FAILED(CreateDevice(fsr, device)) || !TryFeature(fsr))
    {
        FsrDestroy(fsr);
        return nullptr;
    }
    return fsr;
}

FSR_API int FsrEvaluate(Fsr* fsr, ID3D11DeviceContext* context, ID3D11Resource* colour, ID3D11Resource* depth, float jitterX, float jitterY,
    int reset, float frameMilliseconds, float nearPlane, float farPlane, float verticalFov)
{
    if ((fsr->Context == nullptr) || FAILED(fsr->Device12->GetDeviceRemovedReason()))
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    ComPtr<ID3D11DeviceContext4> context4;
    if (FAILED(context->QueryInterface(IID_PPV_ARGS(&context4))))
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    FsrFrame& frame = fsr->Frames[fsr->FrameIndex];
    if (!WaitForFence(fsr, frame.FenceValue) || FAILED(frame.Allocator->Reset()) || FAILED(fsr->List->Reset(frame.Allocator.Get(), nullptr)))
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    ffxReturnCode_t result = Dispatch(fsr, jitterX, jitterY, reset, frameMilliseconds, nearPlane, farPlane, verticalFov);
    if (FAILED(fsr->List->Close()) || (result != FFX_API_RETURN_OK))
    {
        return (result != FFX_API_RETURN_OK) ? (int)result : FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }

    // D3D11 finishes the scene, D3D12 upscales it, then D3D11 carries on
    context4->CopyResource(fsr->Colour11.Get(), colour);
    context4->CopyResource(fsr->Depth11.Get(), depth);
    if (FAILED(context4->Signal(fsr->Fence11.Get(), fsr->FenceValue + 1)))
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    context4->Flush(); // the signal only reaches the GPU with this
    fsr->FenceValue++;
    fsr->Queue->Wait(fsr->Fence12.Get(), fsr->FenceValue);
    ID3D12CommandList* lists[] = { fsr->List.Get() };
    fsr->Queue->ExecuteCommandLists(1, lists);
    fsr->FenceValue++;
    if (FAILED(fsr->Queue->Signal(fsr->Fence12.Get(), fsr->FenceValue)) || FAILED(context4->Wait(fsr->Fence11.Get(), fsr->FenceValue)))
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
    frame.FenceValue = fsr->FenceValue;
    fsr->FrameIndex = (fsr->FrameIndex + 1) % FrameCount;
    return FFX_API_RETURN_OK;
}
