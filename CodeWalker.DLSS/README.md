# CodeWalker.DLSS

A small wrapper that lets the world view use NVIDIA DLSS Super Resolution (no frame generation).

The SDK is not in this repository, because the NVIDIA RTX SDKs License does not allow distributing it on its own or under
an open source licence. Without it this project builds nothing, and CodeWalker runs with its DLSS option unavailable.
To build with DLSS, take release v310.9.16 of https://github.com/NVIDIA/DLSS and copy:

| from the SDK | to |
|---|---|
| `include/nvsdk_ngx.h`, `nvsdk_ngx_defs.h`, `nvsdk_ngx_params.h`, `nvsdk_ngx_helpers_d3d.h` | `sdk/include/` |
| `lib/Windows_x86_64/x64/nvsdk_ngx_s.lib` | `sdk/lib/` |
| `lib/Windows_x86_64/rel/nvngx_dlss.dll` | `sdk/bin/` |
| `LICENSE.txt` | `sdk/` |

The build puts `nvngx_dlss.dll` (unmodified, signed by NVIDIA) and its licence next to CodeWalker.exe. Read the licence before
sharing a build that contains them: it has conditions on attribution, end user terms and commercial releases.
