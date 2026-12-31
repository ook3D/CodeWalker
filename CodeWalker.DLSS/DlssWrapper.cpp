// Flat C exports over the NVIDIA NGX SDK, so the D3D12 renderer can call DLSS Super Resolution through P/Invoke.
#include <d3d12.h>
#include <windows.h>
#include <map>
#include <mutex>
#include <new>
#include <string>
#include "nvsdk_ngx.h"
#include "nvsdk_ngx_defs.h"
#include "nvsdk_ngx_params.h"
#include "nvsdk_ngx_helpers_d3d.h"

#define DLSS_API extern "C" __declspec(dllexport)

// A locally generated GUID. NGX needs one from applications that have no ID assigned by NVIDIA.
static const char* ProjectId = "5b0c1f0e-6a53-4c0e-9d0b-3f1c7f2a86d4";

// One per window that uses DLSS.
struct Dlss
{
    ID3D12Device* Device = nullptr;
    NVSDK_NGX_Parameter* Parameters = nullptr;
};

// NGX may only be used by one thread at a time, and every window has a render thread of its own.
static std::mutex Lock;

// D3D12 has one device per GPU in a process, and shutting NGX down on it would end DLSS in all windows. So the last one does it.
static std::map<ID3D12Device*, int> Users;

// NGX looks for nvngx_dlss.dll next to the program, which is not where this DLL is when another program hosts it.
static const std::wstring& GetFolder()
{
    static const std::wstring folder = []
    {
        std::wstring path;
        HMODULE module = nullptr;
        if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            reinterpret_cast<LPCWSTR>(&GetFolder), &module))
        {
            path.resize(32768);
            path.resize(GetModuleFileNameW(module, &path[0], (DWORD)path.size()));
            path.resize(path.find_last_of(L'\\') + 1);
        }
        return path;
    }();
    return folder;
}

static NVSDK_NGX_Result AddUser(ID3D12Device* device, const wchar_t* dataPath)
{
    auto user = Users.find(device);
    if (user != Users.end())
    {
        user->second++;
        return NVSDK_NGX_Result_Success;
    }
    static const wchar_t* const paths[] = { GetFolder().c_str() };
    NVSDK_NGX_FeatureCommonInfo info = {};
    info.PathListInfo.Path = paths;
    info.PathListInfo.Length = 1;
    NVSDK_NGX_Result result = NVSDK_NGX_D3D12_Init_with_ProjectID(ProjectId, NVSDK_NGX_ENGINE_TYPE_CUSTOM, "1.0", dataPath, device, &info);
    if (NVSDK_NGX_SUCCEED(result))
    {
        device->AddRef();
        Users[device] = 1;
    }
    return result;
}

static void RemoveUser(ID3D12Device* device)
{
    if (--Users[device] == 0)
    {
        Users.erase(device);
        NVSDK_NGX_D3D12_Shutdown1(device);
        device->Release();
    }
}

static void Destroy(Dlss* dlss)
{
    if (dlss->Parameters != nullptr)
    {
        NVSDK_NGX_D3D12_DestroyParameters(dlss->Parameters);
    }
    RemoveUser(dlss->Device);
    delete dlss;
}

// The GPU has to be done with every feature, and all of them released.
DLSS_API void DlssDestroy(Dlss* dlss)
{
    std::lock_guard<std::mutex> guard(Lock);
    Destroy(dlss);
}

// Returns an NVSDK_NGX_Result: 1 when DLSS can be used on this device.
DLSS_API int DlssCreate(ID3D12Device* device, const wchar_t* dataPath, Dlss** created)
{
    std::lock_guard<std::mutex> guard(Lock);
    *created = nullptr;
    NVSDK_NGX_Result result = AddUser(device, dataPath);
    if (NVSDK_NGX_FAILED(result))
    {
        return (int)result;
    }
    Dlss* dlss = new (std::nothrow) Dlss();
    if (dlss == nullptr)
    {
        RemoveUser(device);
        return (int)NVSDK_NGX_Result_Fail;
    }
    dlss->Device = device;

    result = NVSDK_NGX_D3D12_GetCapabilityParameters(&dlss->Parameters);
    if (NVSDK_NGX_FAILED(result))
    {
        dlss->Parameters = nullptr;
        Destroy(dlss);
        return (int)result;
    }

    int available = 0;
    dlss->Parameters->Get(NVSDK_NGX_Parameter_SuperSampling_Available, &available);
    if (available == 0)
    {
        int reason = (int)NVSDK_NGX_Result_FAIL_FeatureNotSupported;
        dlss->Parameters->Get(NVSDK_NGX_Parameter_SuperSampling_FeatureInitResult, &reason);
        Destroy(dlss);
        return (reason == (int)NVSDK_NGX_Result_Success) ? (int)NVSDK_NGX_Result_FAIL_FeatureNotSupported : reason;
    }
    *created = dlss;
    return (int)NVSDK_NGX_Result_Success;
}

DLSS_API int DlssGetRenderSize(Dlss* dlss, int quality, unsigned int width, unsigned int height, unsigned int* renderWidth, unsigned int* renderHeight)
{
    std::lock_guard<std::mutex> guard(Lock);
    *renderWidth = 0;
    *renderHeight = 0;
    void* callback = nullptr;
    dlss->Parameters->Get(NVSDK_NGX_Parameter_DLSSOptimalSettingsCallback, &callback);
    if (callback == nullptr)
    {
        return (int)NVSDK_NGX_Result_FAIL_OutOfDate;
    }
    dlss->Parameters->Set(NVSDK_NGX_Parameter_Width, width);
    dlss->Parameters->Set(NVSDK_NGX_Parameter_Height, height);
    dlss->Parameters->Set(NVSDK_NGX_Parameter_PerfQualityValue, quality);
    dlss->Parameters->Set(NVSDK_NGX_Parameter_RTXValue, 0);
    NVSDK_NGX_Result result = ((PFN_NVSDK_NGX_DLSS_GetOptimalSettingsCallback)callback)(dlss->Parameters);
    if (NVSDK_NGX_SUCCEED(result))
    {
        dlss->Parameters->Get(NVSDK_NGX_Parameter_OutWidth, renderWidth);
        dlss->Parameters->Get(NVSDK_NGX_Parameter_OutHeight, renderHeight);
    }
    return (int)result;
}

// Records into the command list, which has to reach the GPU before or with the first DlssEvaluate.
DLSS_API int DlssCreateFeature(Dlss* dlss, ID3D12GraphicsCommandList* list, int quality, unsigned int renderWidth, unsigned int renderHeight,
    unsigned int width, unsigned int height, NVSDK_NGX_Handle** feature)
{
    std::lock_guard<std::mutex> guard(Lock);
    *feature = nullptr;
    // Performance mode defaults to preset M, whose extra cost at 4K is more than the smaller scene saves over Quality.
    dlss->Parameters->Set(NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Performance, (unsigned int)NVSDK_NGX_DLSS_Hint_Render_Preset_K);
    NVSDK_NGX_DLSS_Create_Params params = {};
    params.Feature.InWidth = renderWidth;
    params.Feature.InHeight = renderHeight;
    params.Feature.InTargetWidth = width;
    params.Feature.InTargetHeight = height;
    params.Feature.InPerfQualityValue = (NVSDK_NGX_PerfQuality_Value)quality;
    params.InFeatureCreateFlags = NVSDK_NGX_DLSS_Feature_Flags_IsHDR | NVSDK_NGX_DLSS_Feature_Flags_MVLowRes
        | NVSDK_NGX_DLSS_Feature_Flags_DepthInverted | NVSDK_NGX_DLSS_Feature_Flags_AutoExposure;
    return (int)NGX_D3D12_CREATE_DLSS_EXT(list, 1, 1, feature, dlss->Parameters, &params);
}

// Records into the command list. The inputs have to be in NON_PIXEL_SHADER_RESOURCE and the output in UNORDERED_ACCESS, and stay so.
// It leaves its own descriptor heaps, root signature and pipeline set.
DLSS_API int DlssEvaluate(Dlss* dlss, ID3D12GraphicsCommandList* list, NVSDK_NGX_Handle* feature, ID3D12Resource* colour, ID3D12Resource* depth,
    ID3D12Resource* motion, ID3D12Resource* output, unsigned int renderWidth, unsigned int renderHeight,
    float jitterX, float jitterY, int reset, float frameMilliseconds)
{
    std::lock_guard<std::mutex> guard(Lock);
    NVSDK_NGX_D3D12_DLSS_Eval_Params params = {};
    params.Feature.pInColor = colour;
    params.Feature.pInOutput = output;
    params.pInDepth = depth;
    params.pInMotionVectors = motion;
    params.InJitterOffsetX = jitterX;
    params.InJitterOffsetY = jitterY;
    params.InRenderSubrectDimensions.Width = renderWidth;
    params.InRenderSubrectDimensions.Height = renderHeight;
    params.InReset = reset;
    params.InFrameTimeDeltaInMsec = frameMilliseconds;
    return (int)NGX_D3D12_EVALUATE_DLSS_EXT(list, feature, dlss->Parameters, &params);
}

// Frees its textures at once, so the GPU has to be done with it.
DLSS_API void DlssReleaseFeature(NVSDK_NGX_Handle* feature)
{
    std::lock_guard<std::mutex> guard(Lock);
    NVSDK_NGX_D3D12_ReleaseFeature(feature);
}
