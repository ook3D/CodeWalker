// Flat C exports over the AMD FSR SDK, so the D3D12 renderer can call FSR Upscaling through P/Invoke.
#include <d3d12.h>
#include <windows.h>
#include <wrl/client.h>
#include <mutex>
#include <new>
#include <string>
#include "sdk/api/include/ffx_api_loader.h"
#include "sdk/api/include/dx12/ffx_api_dx12.h"
#include "sdk/upscalers/include/ffx_upscale.h"

using Microsoft::WRL::ComPtr;

#define FSR_API extern "C" __declspec(dllexport)

// One per window that uses FSR.
struct Fsr
{
    HMODULE Library = nullptr;
    ffxFunctions Api = {};
    ComPtr<ID3D12Device> Device;
};

struct FsrFeature
{
    ffxContext Context = nullptr;
    FfxApiDimensions2D RenderSize = {};
    FfxApiDimensions2D OutputSize = {};
    char Version[32] = {};
};

// Every window has a render thread of its own, and nothing says that the SDK expects calls from several.
static std::mutex Lock;

// The SDK can throw or crash, eg when it fails to make a resource, and that must not reach the .NET code.
template <typename Call> static ffxReturnCode_t Guarded(Call call)
{
    std::lock_guard<std::mutex> guard(Lock);
    try
    {
        return call();
    }
    catch (...)
    {
        return FFX_API_RETURN_ERROR_RUNTIME_ERROR;
    }
}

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
    backend.device = fsr->Device.Get();
    ffxQueryDescUpscaleGetRenderResolutionFromQualityMode query = {};
    query.header.type = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETRENDERRESOLUTIONFROMQUALITYMODE;
    query.header.pNext = &backend.header;
    query.displayWidth = width;
    query.displayHeight = height;
    query.qualityMode = quality;
    query.pOutRenderWidth = renderWidth;
    query.pOutRenderHeight = renderHeight;
    return (int)Guarded([&] { return fsr->Api.Query(nullptr, &query.header); });
}

// Frees its textures at once, so the GPU has to be done with it.
FSR_API void FsrReleaseFeature(Fsr* fsr, FsrFeature* feature)
{
    if (feature->Context != nullptr)
    {
        Guarded([&] { return fsr->Api.DestroyContext(&feature->Context, nullptr); });
    }
    delete feature;
}

FSR_API int FsrCreateFeature(Fsr* fsr, unsigned int renderWidth, unsigned int renderHeight, unsigned int width, unsigned int height, FsrFeature** created)
{
    *created = nullptr;
    FsrFeature* feature = new (std::nothrow) FsrFeature();
    if (feature == nullptr)
    {
        return FFX_API_RETURN_ERROR_MEMORY;
    }
    feature->RenderSize = { renderWidth, renderHeight };
    feature->OutputSize = { width, height };

    ffxCreateBackendDX12Desc backend = {};
    backend.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
    backend.device = fsr->Device.Get();
    ffxCreateContextDescUpscaleVersion version = {};
    version.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE_VERSION;
    version.header.pNext = &backend.header;
    version.version = FFX_UPSCALER_VERSION;
    ffxCreateContextDescUpscale desc = {};
    desc.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE;
    desc.header.pNext = &version.header;
    desc.flags = FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE | FFX_UPSCALE_ENABLE_DEPTH_INVERTED | FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
    desc.maxRenderSize = feature->RenderSize;
    desc.maxUpscaleSize = feature->OutputSize;
    ffxReturnCode_t result = Guarded([&] { return fsr->Api.CreateContext(&feature->Context, &desc.header, nullptr); });
    if (result != FFX_API_RETURN_OK)
    {
        feature->Context = nullptr;
        FsrReleaseFeature(fsr, feature);
        return (int)result;
    }

    ffxQueryGetProviderVersion query = {};
    query.header.type = FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION;
    if ((Guarded([&] { return fsr->Api.Query(&feature->Context, &query.header); }) == FFX_API_RETURN_OK) && (query.versionName != nullptr))
    {
        strncpy_s(feature->Version, query.versionName, _TRUNCATE);
    }
    *created = feature;
    return FFX_API_RETURN_OK;
}

// The version in use for a feature, as the SDK picks the best one for the GPU.
FSR_API void FsrGetVersion(FsrFeature* feature, char* version, int size)
{
    strncpy_s(version, size, feature->Version, _TRUNCATE);
}

// The GPU has to be done with every feature, and all of them released.
FSR_API void FsrDestroy(Fsr* fsr)
{
    HMODULE library = fsr->Library;
    delete fsr;
    if (library != nullptr)
    {
        FreeLibrary(library);
    }
}

// A small trial run of what every later start does, as only that shows whether the GPU and driver have all that the shaders need.
static bool TryFeature(Fsr* fsr)
{
    unsigned int width = 0;
    unsigned int height = 0;
    FsrFeature* feature = nullptr;
    if ((FsrGetRenderSize(fsr, FFX_UPSCALE_QUALITY_MODE_QUALITY, 384, 216, &width, &height) != FFX_API_RETURN_OK)
        || (FsrCreateFeature(fsr, width, height, 384, 216, &feature) != FFX_API_RETURN_OK))
    {
        return false;
    }
    FsrReleaseFeature(fsr, feature);
    return true;
}

// Returns null when FSR can't be used on this device.
FSR_API Fsr* FsrCreate(ID3D12Device* device)
{
    Fsr* fsr = new (std::nothrow) Fsr();
    if (fsr == nullptr)
    {
        return nullptr;
    }
    fsr->Device = device;
    if (!LoadApi(fsr) || !TryFeature(fsr))
    {
        FsrDestroy(fsr);
        return nullptr;
    }
    return fsr;
}

// Records into the command list. The inputs have to be in NON_PIXEL_SHADER_RESOURCE and the output in UNORDERED_ACCESS, and stay so.
// It leaves its own descriptor heaps, root signature and pipeline set. At most three of these may wait for the GPU.
FSR_API int FsrEvaluate(Fsr* fsr, FsrFeature* feature, ID3D12GraphicsCommandList* list, ID3D12Resource* colour, ID3D12Resource* depth,
    ID3D12Resource* motion, ID3D12Resource* output, float jitterX, float jitterY, int reset, float frameMilliseconds,
    float nearPlane, float farPlane, float verticalFov)
{
    ffxDispatchDescUpscale desc = {};
    desc.header.type = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
    desc.commandList = list;
    desc.color = ffxApiGetResourceDX12(colour, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.depth = ffxApiGetResourceDX12(depth, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.motionVectors = ffxApiGetResourceDX12(motion, FFX_API_RESOURCE_STATE_COMPUTE_READ);
    desc.output = ffxApiGetResourceDX12(output, FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
    desc.jitterOffset = { jitterX, jitterY };
    desc.motionVectorScale = { 1.0f, 1.0f }; // they are in render pixels already
    desc.renderSize = feature->RenderSize;
    desc.upscaleSize = feature->OutputSize;
    desc.frameTimeDelta = frameMilliseconds;
    desc.preExposure = 1.0f;
    desc.reset = (reset != 0);
    desc.cameraNear = nearPlane;
    desc.cameraFar = farPlane;
    desc.cameraFovAngleVertical = verticalFov;
    desc.viewSpaceToMetersFactor = 1.0f;
    return (int)Guarded([&] { return fsr->Api.Dispatch(&feature->Context, &desc.header); });
}
