// Flat C exports over the NVIDIA NGX SDK, so the D3D11 renderer can call DLSS Super Resolution through P/Invoke.
#include <d3d11.h>
#include "nvsdk_ngx.h"
#include "nvsdk_ngx_defs.h"
#include "nvsdk_ngx_params.h"
#include "nvsdk_ngx_helpers_d3d.h"

#define DLSS_API extern "C" __declspec(dllexport)

// A locally generated GUID. NGX needs one from applications that have no ID assigned by NVIDIA.
static const char* ProjectId = "5b0c1f0e-6a53-4c0e-9d0b-3f1c7f2a86d4";

static NVSDK_NGX_Parameter* Capabilities = nullptr;

DLSS_API void DlssShutdown(ID3D11Device* device)
{
    if (Capabilities != nullptr)
    {
        NVSDK_NGX_D3D11_DestroyParameters(Capabilities);
        Capabilities = nullptr;
    }
    NVSDK_NGX_D3D11_Shutdown1(device);
}

// Returns an NVSDK_NGX_Result: 1 when DLSS can be used on this device.
DLSS_API int DlssInit(ID3D11Device* device, const wchar_t* dataPath)
{
    NVSDK_NGX_Result result = NVSDK_NGX_D3D11_Init_with_ProjectID(ProjectId, NVSDK_NGX_ENGINE_TYPE_CUSTOM, "1.0", dataPath, device);
    if (NVSDK_NGX_FAILED(result))
    {
        return (int)result;
    }

    result = NVSDK_NGX_D3D11_GetCapabilityParameters(&Capabilities);
    if (NVSDK_NGX_FAILED(result))
    {
        Capabilities = nullptr;
        DlssShutdown(device);
        return (int)result;
    }

    int available = 0;
    Capabilities->Get(NVSDK_NGX_Parameter_SuperSampling_Available, &available);
    if (available == 0)
    {
        int reason = (int)NVSDK_NGX_Result_FAIL_FeatureNotSupported;
        Capabilities->Get(NVSDK_NGX_Parameter_SuperSampling_FeatureInitResult, &reason);
        DlssShutdown(device);
        return (reason == (int)NVSDK_NGX_Result_Success) ? (int)NVSDK_NGX_Result_FAIL_FeatureNotSupported : reason;
    }
    return (int)NVSDK_NGX_Result_Success;
}

DLSS_API int DlssGetRenderSize(int quality, unsigned int width, unsigned int height, unsigned int* renderWidth, unsigned int* renderHeight)
{
    if (Capabilities == nullptr)
    {
        return (int)NVSDK_NGX_Result_FAIL_NotInitialized;
    }
    void* callback = nullptr;
    Capabilities->Get(NVSDK_NGX_Parameter_DLSSOptimalSettingsCallback, &callback);
    if (callback == nullptr)
    {
        return (int)NVSDK_NGX_Result_FAIL_OutOfDate;
    }
    Capabilities->Set(NVSDK_NGX_Parameter_Width, width);
    Capabilities->Set(NVSDK_NGX_Parameter_Height, height);
    Capabilities->Set(NVSDK_NGX_Parameter_PerfQualityValue, quality);
    Capabilities->Set(NVSDK_NGX_Parameter_RTXValue, 0);
    NVSDK_NGX_Result result = ((PFN_NVSDK_NGX_DLSS_GetOptimalSettingsCallback)callback)(Capabilities);
    if (NVSDK_NGX_SUCCEED(result))
    {
        Capabilities->Get(NVSDK_NGX_Parameter_OutWidth, renderWidth);
        Capabilities->Get(NVSDK_NGX_Parameter_OutHeight, renderHeight);
    }
    return (int)result;
}

DLSS_API int DlssCreateFeature(ID3D11DeviceContext* context, int quality, unsigned int renderWidth, unsigned int renderHeight,
    unsigned int width, unsigned int height, NVSDK_NGX_Handle** feature)
{
    if (Capabilities == nullptr)
    {
        return (int)NVSDK_NGX_Result_FAIL_NotInitialized;
    }
    // Performance mode defaults to preset M, whose extra cost at 4K is more than the smaller scene saves over Quality.
    Capabilities->Set(NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Performance, (unsigned int)NVSDK_NGX_DLSS_Hint_Render_Preset_K);
    NVSDK_NGX_DLSS_Create_Params params = {};
    params.Feature.InWidth = renderWidth;
    params.Feature.InHeight = renderHeight;
    params.Feature.InTargetWidth = width;
    params.Feature.InTargetHeight = height;
    params.Feature.InPerfQualityValue = (NVSDK_NGX_PerfQuality_Value)quality;
    params.InFeatureCreateFlags = NVSDK_NGX_DLSS_Feature_Flags_IsHDR | NVSDK_NGX_DLSS_Feature_Flags_MVLowRes
        | NVSDK_NGX_DLSS_Feature_Flags_DepthInverted | NVSDK_NGX_DLSS_Feature_Flags_AutoExposure;
    return (int)NGX_D3D11_CREATE_DLSS_EXT(context, feature, Capabilities, &params);
}

DLSS_API int DlssEvaluate(ID3D11DeviceContext* context, NVSDK_NGX_Handle* feature, ID3D11Resource* colour, ID3D11Resource* depth,
    ID3D11Resource* motion, ID3D11Resource* output, unsigned int renderWidth, unsigned int renderHeight,
    float jitterX, float jitterY, int reset, float frameMilliseconds)
{
    if (Capabilities == nullptr)
    {
        return (int)NVSDK_NGX_Result_FAIL_NotInitialized;
    }
    NVSDK_NGX_D3D11_DLSS_Eval_Params params = {};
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
    return (int)NGX_D3D11_EVALUATE_DLSS_EXT(context, feature, Capabilities, &params);
}

DLSS_API void DlssReleaseFeature(NVSDK_NGX_Handle* feature)
{
    if (feature != nullptr)
    {
        NVSDK_NGX_D3D11_ReleaseFeature(feature);
    }
}
