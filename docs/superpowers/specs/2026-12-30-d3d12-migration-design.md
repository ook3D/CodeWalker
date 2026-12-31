# Direct3D 12 migration - design

Date: 2026-12-30. Branch: `d3d12`. Status: awaiting review.

## Goal

All 3D views render with Direct3D 12 through Vortice. Direct3D 11 is removed, with no fallback.

Decided by the user: D3D12 only, Vortice, own branch, the user makes the commits.

Success:

- World view, ped, vehicle and model viewers and the particle editor look the same as on `NET9` (compared by picture).
- DLSS and FSR work through their D3D12 versions, without a second device or shared textures.
- Frame time in the reference scenes is no worse than on `NET9`, or the difference is known and explained.
- No project references `SharpDX.Direct3D11`, `SharpDX.DXGI`, `SharpDX.D3DCompiler` or `SharpDX.Direct2D1`.
- No D3D12 debug layer errors in the reference scenes.

Out of scope: new visual features, ray tracing, drawing from several threads, replacing the `SharpDX` maths types (used in 70
Core files that have nothing to do with rendering), XInput and XAudio2.

## What is there now

62 files use D3D11, with about 770 calls on one immediate context. There are no deferred contexts, stream output, geometry or
tessellation shaders. There are 104 compiled shaders: 61 vertex, 38 pixel, 5 compute.

Checked with a throwaway test (Vortice 3.8.3, .NET 9):

| Question | Result |
|---|---|
| Do child controls with a cut `Region` show over the flip-model output D3D12 requires? | yes, also after moving and resizing |
| Do the compiled shaders load as they are? | all 61 vertex and 36 of 38 pixel shaders; `CablePS` and `CablePS_Deferred` were refused, cause not found yet; compute shaders not tried |
| Can one root signature serve them all? | yes for all that loaded; the highest slots in use are 11 constant buffers, 16 textures and 2 samplers |

## Approach

A small rendering layer on D3D12, in `CodeWalker/Rendering/Direct3D12/`, with the same shape as the D3D11 types the code uses now:
`Device`, `DeviceContext`, `Buffer`, `Texture2D`, views, state objects. The context remembers what is bound and turns it into
pipeline states, descriptors and barriers when something is drawn. Existing files then mostly change their `using` lines.

Rejected:

- Rewriting the renderer around explicit passes in one go: nothing would run for a long time, and faults could not be told apart.
- D3D11On12: still D3D11.

The cost: the first version keeps the D3D11 way of drawing, so it gains no speed by itself. Stage 5 is for that.

All viewers share the same shader classes, so they switch over together, not one by one.

## The layer

| Part | Design |
|---|---|
| frames | 2 in flight; one command list per frame; one fence. Everything released goes on a queue until the GPU has finished with it |
| output | flip-model swap chain, 2 buffers. It cannot be multisampled, so the scene is drawn to a 4x target and resolved; sRGB through the view |
| constant buffers | each update takes a new piece of a per-frame upload ring; draws bind the latest piece |
| textures, static buffers | default heap, uploaded through the copy ring on the render thread, with the existing limit per frame |
| descriptors | one shader-visible heap per type, used as a ring; tables are rebuilt only when a binding changed; empty slots get null descriptors |
| pipeline states | made from shaders, layout, blend, depth, raster, topology and target formats; cached in memory and on disk, so later starts do not stutter |
| resource states | tracked per subresource, barriers batched before draws |
| readback, timers | readback heap and timestamp query heap; replaces staging textures and `FrameBenchmark` queries |
| lost device | reported with the reason; the app says so instead of showing an empty view |

Needs feature level 11_0 and Windows 10. Shaders stay as they are, except the cable shader.

## Stages

Each stage ends with a state worth committing.

1. **Reference.** On D3D11: pictures and frame times of fixed scenes for each viewer (city, water, night, interior, vegetation,
   ped, vehicle, model, particles; with upscaling off, DLSS and FSR).
2. **Layer.** Built beside the old renderer, with its own tests against the software device (WARP) and debug layer.
3. **Switch.** All rendering files and tests move over; the app runs on D3D12 with upscaling off. This is the stage in which views
   can be broken between commits.
4. **Upscalers.** DLSS and FSR through D3D12; the FSR sharing code and second device go. D3D11 packages and leftovers go.
5. **Speed.** Measure first; then reduce the costs that show up, such as redundant bindings, or uploads moved to the copy queue.

## Tests

- Layer: constants, uploads, readback, state tracking, release after use, pipeline cache.
- Existing D3D11 render tests are ported, not dropped.
- Pictures against stage 1 with a tolerance; differences are shown to the user, not accepted silently.
- Resize, minimise, switching monitors, several windows open at once, closing during loading, a lost device.

## Risks

- **Memory:** D3D12 has no driver-managed residency; caches over budget fail instead of slowing down. The cache limits follow the
  reported video memory budget.
- **Stutter** when a pipeline state is first needed: known combinations are made at start.
- **Several windows:** each has its own device today; that stays.
- **Older hardware** without D3D12 loses the 3D views; the message says so.
