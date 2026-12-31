# CodeWalker.FSR

A small wrapper that lets the world view use AMD FSR Upscaling (no frame generation), on AMD, Intel and NVIDIA GPUs.

The files in `sdk/` are an unmodified part of release v2.4.0 of https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK:

| from the SDK (`Kits/FidelityFX/`) | to |
|---|---|
| `api/include/ffx_api.h`, `ffx_api_types.h`, `ffx_api_loader.h` and `dx12/ffx_api_dx12.h` | `sdk/api/include/` |
| `upscalers/include/ffx_upscale.h` | `sdk/upscalers/include/` |
| `signedbin/amd_fidelityfx_loader_dx12.dll`, `amd_fidelityfx_upscaler_dx12.dll` (signed by AMD) | `sdk/signedbin/` |
| `docs/license.md` | `sdk/LICENSE.txt` |

They can be in a public repository and in a shared build. The licence lists all of them, the DLLs included, under MIT terms,
and lets everything else be redistributed in binary form. Both ask for the licence text to go along, so the build puts it next
to CodeWalker.exe as `amd_fidelityfx.LICENSE.txt`. The DLLs may not be reverse engineered.

Without the DLLs this project builds nothing, and CodeWalker runs with its FSR options unavailable.

## How it works

The wrapper records FSR into the renderer's own D3D12 command list, between the scene and the overlays. The SDK leaves its own
descriptor heaps, root signature and pipeline behind there, so `DeviceContext.RecordExternal` sets those of the renderer again.

The SDK picks the version: FSR 4 on the Radeon GPUs that can run it, FSR 3.1 on all others. To update, replace the files above
with those of a newer release. `FFX_UPSCALER_VERSION` in the headers tells the DLL which one this was built for.
