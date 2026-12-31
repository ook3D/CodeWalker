# GPU-driven world rendering - design

Date: 2026-12-30. Branch: `d3d12`. Status: approved 2026-12-30 (decisions below). Replaces stage 5 ("Speed") of the
[Direct3D 12 migration](2026-12-30-d3d12-migration-design.md) and starts after its stage 4.

Line numbers are from the uncommitted working tree of 2026-12-30 and may be off by a few lines.

## Decision

The world view gets a **GPU scene**: every loaded entity, mesh and material lives in GPU buffers that change only when something
streams in, streams out or is edited. Compute shaders decide each frame what is visible, at which LOD, and in which shadow
cascade, and write the draw commands themselves. The CPU issues one command per group of similar meshes instead of one per mesh.

- It is built **beside** the current drawing code, on the same device and in the same command list. Water, hair, sky, selection and
  the ped, vehicle, model and particle viewers keep the current code.
- Minimum for the world view: a Direct3D 12 GPU with **resource binding tier 2**, feature level 11_0, Windows 10. The viewers keep
  today's minimum.
- Shaders use **Shader Model 5.1** with the current compiler. No new runtime files.
- Order: shadows, solid geometry, culling and LOD, occlusion, then grass and lights.

What to expect: less CPU time per frame in the world view, most of all in dense areas and on slower processors. It will **not** fix
the streaming hitches, and it does nothing for the viewers.

## Where the time goes today

Existing measurements only (RTX 5080, Ryzen 7 9800X3D, 1920x1080, no upscaling). Medians in ms for a still camera with streaming
finished; means for the flight.

| Scene | Frame | CPU shadows | CPU solid | CPU entity submit | CPU LOD + ymaps | GPU total | Geometry draws (shadow part) |
|---|---|---|---|---|---|---|---|
| City | 2.67 | 0.91 | 0.60 | 0.42 | 0.32 | 1.37 | 7,393 (4,274) |
| Interior | 3.35 | 1.07 | 0.67 | 0.65 | 0.34 | 1.80 | 8,143 (5,182) |
| Vegetation | 2.52 | 0.71 | 0.52 | 0.44 | 0.22 | 2.48 | 7,820 (4,749) |
| City, flying | 4.90 | 1.41 | 1.20 | 1.01 | 0.48 | 1.37 | 10,734 (6,194) |

- City and interior wait for the CPU. The four CPU columns are over 80% of the frame, and all four are what this design moves.
- A frame cannot get shorter than its GPU time. City could drop towards 1.4 ms at the very best. Vegetation is already at
  its GPU limit; only less GPU work helps there (occlusion and grass culling).
- The city flight had 228 of 6,125 frames over 10 ms, worst 88.6 ms, spread over all phases. That fits garbage collection and streaming,
  but this is not proven. GPU-driven rendering does not address it.
- The data says nothing about other GPUs, hidden geometry, video memory, or large edited projects.

## What moves and what stays

### Moves to the GPU

| Work | Today | On the GPU | Benefit | Risk |
|---|---|---|---|---|
| Shadow cascade culling and draws | CPU tests every caster against every cascade, one draw each (`ShaderManager.cs:972-1051`) | cull per cascade in compute, indirect draws | **high**, the largest CPU cost | medium |
| Solid, cutout, tree, terrain, decal, alpha and glass draws | textures and about 200 bytes of constants set per mesh per frame (`ShaderManager.cs:1145`, `BasicShader.cs:631-925`) | one persistent material record per mesh, indirect draws | **high** | high: many material rules to carry over |
| Building the draw list | one entry per mesh per frame (`Renderer.cs:3837-4048`) | nothing to build; the list is persistent | **high** | medium |
| Entity frustum culling and LOD choice | `RenderLodManager`, walks linked lists (`Renderer.cs:4902-5273`) | compute, a few passes over the entity table | **medium** | high: must match the rules exactly, including edited maps |
| Occlusion culling | none | test bounds against a depth pyramid (Hi-Z) | GPU time only; size unknown | medium |
| Culling single grass blades/bushes | whole batches only (`Renderer.cs:3278-3330`) | cull per instance | medium in vegetation, where the GPU is the limit | low |
| LOD and HD light culling | LOD lights drawn for whole ymaps, HD lights one draw each without a frustum test (`DeferredScene.cs:433-620`) | cull per light, indirect instanced draws | medium: lights are 0.4-0.7 ms GPU in city and interior | low |
| HD/LOD light swap | rebuilds and uploads the ymap's whole light buffer (`Renderer.cs:5068-5090`, `:2240`) | one bit per light | small on average, removes spikes | low |

### Already on the GPU

Vertex skinning and ped cloth (`BasicShader.cs:608-629`), exposure and bloom (compute, `PostProcessor.cs:723-745`), grass
instancing, and texture decompression: textures are uploaded in their BC format (`Renderable.cs:1456-1543`), so there is no
decoding to move.

### Possible, but slower or pointless

| Work | Why not |
|---|---|
| Skeleton, clip and expression evaluation (`Renderable.cs:472-726`) | few skeletons, branch-heavy, and picking and selection need the bones on the CPU. Moving it means a second animation system for no visible gain |
| Particle simulation | at most 4,000 per emitter (`ParticleSystem.cs:387`), and a particle frame takes 0.25 ms in total. It uses ordered random numbers and keyframes that match the game; a GPU version would be a second implementation to keep in step |
| Sky, clouds, cascade matrices | sky and clouds take about 0.015 ms of CPU; the matrices are a handful of calculations once per frame |
| Sorting transparent meshes | only the forward-alpha list is sorted (`ShaderManager.cs:1109-1133`) and it is short; a GPU sort costs more than it saves |
| Selection outlines, gizmos, path and bounds lines | a handful of draws; 0.09 ms at most for all overlays |
| Water quads, hair | special depth and stencil steps per object, few objects |
| Async compute, separate copy queue | GPU time is not the limit, and extra queues add synchronisation faults that are hard to find |

### Stays on the CPU

| Work | Why |
|---|---|
| File reading, decryption, decompression, building meshes | needs game keys and archive formats, already on its own threads |
| Which ymaps are active (`Space.cs:1470-1508`) | depends on streaming, hour, weather and scripts; about 0.1 ms |
| Editing, undo, project files | the CPU copy is the real one; the GPU holds a mirror |
| Mouse picking | tests triangles on CPU data (`WorldForm.cs:4968`, `:5245`) and needs the answer now, not two frames later |
| Loading and unloading decisions | the GPU reports what it needed; the CPU decides within the cache limits |

## Approaches

| | A. Better CPU batching | **B. GPU scene + indirect draws** | C. Meshlets / visibility buffer |
|---|---|---|---|
| Idea | merge repeated models into instanced draws | persistent scene, compute culling, `ExecuteIndirect` | split meshes into clusters, mesh shaders, shade afterwards |
| Moves to the GPU | almost nothing | visibility, LOD, draw building, shadows | everything in B, plus triangle culling |
| Minimum hardware | as now | binding tier 2 | mesh shaders: feature level 12_2 class |
| Existing vertex and pixel shaders | kept | kept, only the inputs change | rewritten |
| Editing a mesh | as now | as now | rebuild clusters on every edit |
| Verdict | not what was asked | **recommended** | too much rewriting and hardware lost |

Two choices inside B:

- **Shader Model 5.1, not 6.x.** 5.1 runs on all Direct3D 12 hardware and has the unbounded texture arrays needed. It keeps the
  current build and the reflection code. 6.6 is neater to write but needs binding tier 3, a new enough system or an extra runtime to
  ship, and more than the software device built into Windows 11 offered when Microsoft last described it (up to 6.2), so
  tests would need an extra package too. The catch: Microsoft has deprecated the 5.1 compiler for Direct3D 12. New shaders avoid
  anything the new compiler rejects, so a later switch is a build change.
- **Binding tier 2.** Tier 1 allows 128 textures per shader stage, which rules out bindless. That excludes the oldest
  Direct3D 12 GPUs, reportedly Intel Haswell and Broadwell graphics and NVIDIA Fermi. The app checks the tier, not a model list.

## Architecture

```
streaming / editing (CPU)                     every frame (GPU, same command list)
-------------------------                     ---------------------------------------------
entity, mesh, material changes  --copy-->     1 LOD + time + flags        -> visible entities
active ymaps, camera, hour      --small-->    2 frustum, cascades, Hi-Z   -> visible instances + counts
                                              3 write draw commands
cache touch, load requests      <--readback-- 4 ExecuteIndirect: shadows, G-buffer, decals
(2-3 frames later)                            5 existing passes: water, hair, sky, overlays
```

### Scene data

One `GpuScene` per world window, in `CodeWalker/Rendering/GpuScene/`. All tables have stable slots with a free list; a freed slot is
reused only after the GPU has finished with it.

| Table | One row per | Holds | About |
|---|---|---|---|
| Entity | loaded entity, MLO interior entities included | position, rotation, scale, bounds, LOD distances, parent, flags, hours, tint, ambient scales, archetype | 128 B |
| Archetype | archetype in use | resident bit, range of meshes, bounds | 32 B |
| Mesh | geometry of a loaded model | vertex and index buffer address, counts, material, pipeline group, model transform | 128 B |
| Material | geometry's shader settings | the values `BasicShader` sets per draw today, plus texture numbers | 256 B |
| Texture | loaded texture | a descriptor at a fixed place in the heap | - |
| Draw item | entity x mesh | the two row numbers and its pipeline group | 16 B |

Rules:

- Only the render thread writes to it, under the lock the frame already takes. Loading threads and forms put changes in a queue.
- Changes are collected per frame and copied as ranges. Moving an entity rewrites one row.
- Geometry stays in the existing 16 MB static blocks (`Device.cs:141`), and vertex formats stay as they are: each draw command
  carries its own vertex and index buffer addresses.
- Moving foliage gets enlarged bounds.
- **Special meshes** (hair, water, cable, fur, sorted forward-alpha, skinned, UV-animated, selected) are drawn by the existing code; a
  flag on the row keeps the GPU from drawing them twice. The CPU works out LOD and visibility for just those entities, in the same
  frame and by the same rules, so they never lag behind the rest of the model.
- Positions stay camera-relative, computed the same way as now, so precision does not change.

### Choosing what to draw

The LOD walk becomes four short compute passes with the same result as `GetEntityChildren` (`Renderer.cs:5152-5224`):

1. For each entity: distance to the camera. If within its own LOD distance, set "child in range" on its parent.
2. An entity is *expanded* if all its children are registered (the CPU keeps this flag) and it is within its child LOD distance or
   has a child in range.
3. An entity is a candidate if its root is in range, all its ancestors are expanded, and it is not. Chains are short, so this is a
   fixed loop.
4. If a drawn entity has a sibling whose model is not loaded, its parent is drawn as well, as today (`Renderer.cs:2273-2301`).

Then flags (hidden, script-only, hour, proxies, maximum LOD), then the frustum for the camera and each cascade test for shadows.

Occlusion uses two rounds: draw what was visible last frame, build the depth pyramid, test the rest against it, draw what appeared.
Nothing pops in late. Depth is reversed (`ShaderManager.cs:254`), so the pyramid keeps the smallest value, taken over all samples
when 4x MSAA is on.

### Drawing

- A pipeline cannot change inside one `ExecuteIndirect`, so draws are grouped by pass, shader, vertex format and raster state: one
  call per group.
- A command is 60 bytes: vertex buffer, index buffer, two numbers (first instance, mesh row) and the draw arguments. Copies of the
  same mesh become one instanced draw.
- The shader reads its instance number from the visible list, then the entity, mesh and material rows. The texture number is the same
  for the whole draw, which avoids the slower non-uniform indexing.
- **Order matters for decals, alpha and glass.** They keep one command per draw item in a fixed order, with an instance count of 0
  or 1. Alpha and glass are not sorted by distance today either (`ShaderManager.cs:810-823`). Opaque meshes need no order.

### What the CPU needs back

Each frame the GPU writes one "needed" bit and one "needed soon" bit per archetype (replacing the prefetch list, `Renderer.cs:5119`),
plus one "visible" bit per entity. The CPU reads them two to three frames later without waiting.

- It keeps those archetypes alive and requests missing ones. A few milliseconds late is nothing next to loading a file.
- Model and texture checks, today done every frame for each visible archetype (`TryGetRenderable`, `Renderer.cs:4488`), run only on
  changes and a few times a second.
- Picking takes the entities under the ray from the loaded ymaps, filtered by the last known visible bits.
- The scene bounds used to fit shadow depth (`Shadowmap.cs:190-203`) are reduced on the GPU and read back. The existing 100 m margin
  covers the delay; after a teleport the active ymaps' extents are used.
- The "LOD parent stuck" report (`Renderer.cs:5158-5195`) keeps running on the CPU for incomplete parents only.

### Changes to the Direct3D 12 layer

The layer imitates an immediate context. That is right for the rest of the app but wrong for this. **Add a small path beside it** and
extend the layer only where both meet.

| Missing today | Change |
|---|---|
| Indirect draws and dispatches, "indirect argument" state | new `IndirectCommands`; state added to `StateTracker` |
| Bindless textures | a second, explicit root signature: texture table without a limit, root constants, scene buffers. The shared one (`RootLayout.cs`) does not change |
| Fixed descriptor places | in a world window, 65,536 entries of the heap are reserved for textures and the ring gets its own part after them. A CPU-side copy refills the reserved part when the heap is replaced (`DescriptorRing.cs:151`). Meshes whose textures do not fit use the old path |
| Partial buffer updates | copy ranges; `UpdateSubresource` replaces whole buffers only (`DeviceContext.cs:1092`) |
| Readback without waiting | ring of readback buffers, one per frame in flight; `MapSubresource` waits |
| Shader loading | new shaders skip `ShaderCore`: it ignores register spaces and loops over `BindCount`, so an unlimited array could be missed without an error (`Shaders.cs:58-62`) |
| Shared state | after the GPU scene has drawn, the context forgets what it thinks is bound |

Counts are kept in ordinary structured buffers with atomic adds, so append buffers are not needed. New shaders go into
`CodeWalker.Shaders` as `cs_5_1`, `vs_5_1` and `ps_5_1` with unbounded descriptor tables enabled; their `.cso` files are committed
like the others.

### Several windows

Windows on one GPU already share the native device and compiled pipelines. The root signature, command signatures and pipelines of the
GPU scene are shared the same way. Scene tables, visible lists and depth pyramid belong to one world window. The viewers never
create them, so they pay nothing. Sharing meshes and textures between windows would save video memory but needs shared ownership
across queues; it is not part of this.

## Stages

Each stage leaves CodeWalker working and is one or more commits. There is no setting or other way to switch: the owner decided
against a toggle. The world view always uses the GPU path where binding tier 2 is available, and rollback is by git commit. Until
stage 8 the old path stays as internal code only: for special meshes, as the reference in tests, and as the automatic fallback when
tier 2 is missing or the GPU path fails. A failure is logged once and lasts until the window is opened again; the frame in which it
happens is drawn on the old path, so nothing goes missing.

| # | Stage | Files | Tests | Result |
|---|---|---|---|---|
| 1 | **Groundwork.** Indirect draws, reserved descriptors, range updates, non-blocking readback, explicit root signature, tier check | `Direct3D12/` (`DeviceContext`, `DescriptorRing`, `StateTracker`, `Resources`, new `IndirectCommands`, `ReadbackRing`), shader project | layer tests on the software device | nothing visible changes |
| 2 | **Shadows.** Scene tables; the CPU still picks entities and sends one bit each; the GPU culls per cascade and draws | new `GpuScene/`, `RenderableCache.cs`, `ShaderManager.cs`, `ShadowShader.cs`, new cull and shadow shaders | cascade lists against the CPU test; slot reuse; edits | removes the largest CPU cost |
| 3 | **Solid geometry.** G-buffer passes in this order: basic, cutout, trees, terrain, decals, alpha and glass; one commit per family | `BasicShader.cs`, `TerrainShader.cs`, `TreesLodShader.cs`, `Renderer.cs`, their HLSL | material rows against the constants set today; small pictures, old against new path | no per-draw work for normal meshes |
| 4 | **Culling and LOD on the GPU.** Entity table drives everything; readback feeds the caches | `Renderer.cs` (`RenderWorld`, `RenderLodManager`), `GpuScene/`, `WorldForm.cs` (picking), LOD shaders | entity lists against `RenderLodManager` | the CPU no longer walks all entities, only the special ones |
| 5 | **Occlusion.** Depth pyramid, two rounds | `DeferredScene.cs`, `GpuScene/`, new shaders | nothing visible may be culled | less GPU work in streets and interiors |
| 6 | **Grass and lights.** Cull per instance and per light; one bit for the HD/LOD swap | `Renderable.cs`, `DeferredScene.cs`, grass and light shaders | instance and light lists against the CPU | less GPU work in vegetation and at night |
| 7 | **Correct shadow casters.** Off-screen objects cast shadows (decision 3) | cull shader, `Shadowmap.cs` | caster behind the camera shades a point in view | the picture changes on purpose |
| 8 | **Clean-up.** Remove the old world drawing path, once the owner says the new one works for them | `ShaderManager.cs`, `Renderer.cs` | whole test suite | one world path; the viewer path stays |

Stage 4 is the hardest. If the work has to stop early, stages 2 and 3 are worth having on their own.

### Stages 1 and 2 as built

- Rows are made when an entity is first drawn and compared with their source at each draw, instead of being reported by every loader
  and editor. That catches moves, edits and texture reloads in the frame they happen. Unloading a model removes its rows at once;
  an entity that is not picked for 600 frames is forgotten.
- A material has the row number of its mesh. A draw item holds only its two row numbers (8 B). The archetype table comes with stage 4.
- Texture places belong to the device, because the descriptor heap does. Windows share them, each with its own count of users.
- Off-screen checks run on WARP, NVIDIA and AMD. An AMD driver ran only the first of several dispatches in one `ExecuteIndirect`
  call, so there is one dispatch per call. Draws are not affected.
- WARP reads constants for shader threads that have already ended, up to 64 KB behind the start of the buffer, and loses the device
  if there is no memory. The frame constants therefore always get 64 KB. Later stages that index constants need the same.

### Stage 3 as built

- **Order.** Every family keeps today's order, one command per draw item and no instancing, not only decals, alpha and glass. The
  depth test is `GreaterEqual`, so of two opaque surfaces in the same place the last one shows, and fences and other alpha-tested
  materials (`AlphaMode` 4) blend by what was drawn before them. The CPU keeps the list while it enqueues, without a sort: a batch
  holds its GPU draws in runs, and what the old path draws of the same batch goes between them. A run ends where the vertex format
  changes or an old-path object comes in, and each run is one `ExecuteIndirect` call. The cost on the CPU: 8 bytes per draw item,
  one call per run, and a pipeline change where the vertex format changes. Shaders with mixed vertex formats give short runs.
- **Who draws what.** Decided per geometry: a shader file that CodeWalker knows, in a family of this stage, with vertices without
  bones. All others stay on the old path: skinned vertices, hair, cable, cloth, fur, water, unknown shader files, animated models
  and simulated cloth, the selected object, and what has no map entity or is drawn a second time in a frame. Alpha, glass and
  cloth materials in render bucket 1 or 7 belong to the list that is sorted by distance and stay there, too.
- **Constants.** The C# functions that fill the constants of the old path fill the rows as well (512 bytes per material), and the
  shaders are the old HLSL compiled again with `GPU_SCENE`. There is one place for each rule. Mesh, material and texture numbers
  come with the command; the shader reads only the entity from a table.
- **What was left over.** On the old path some materials read a texture or constant that the object before them had set. That
  cannot be repeated in a table, so both paths now use a neutral value: no normal or specular map unless the material has one, a
  flat normal and no height for missing terrain layers, zero for missing parameters of `trees_lod2`, and nothing of the last
  object's bones, cloth or interior flag. `LeftoverStateTests` has one case for each.
- **Skipping what did not change.** Each model drawn in a frame is still looked at once, but its rows are only made again if
  something is different. Textures (with their state), transforms, shader, bucket, vertex format and view settings are compared.
  The other fields of a `RenderableGeometry` have a counter, raised by `Changed()`; `GpuChangeTests` reads the compiled program and
  fails if a method writes to one without calling it, or if a shader class starts to use something that is not compared.
- **The view test** runs on the GPU with the operations of `Frustum.ContainsAABBNoClip` in the same order, for what the CPU has put
  through that test. Until stage 4 it only confirms the CPU's result. Parents drawn for children that are still loading, space
  entities, the map view and orthographic views are not tested, as today.
- **Failure.** The scene exists also without shadows. If any part of it fails, all draws of the frame go back into the batches in
  their places, and the frame continues on the old path.
- **Rounding.** On WARP both paths give the same bits. The drivers of real cards optimise the two versions of a pixel shader
  differently: in the G-buffer a few samples differ by one step of 255, in forward HDR many by less than one step. Depth is equal.
- Still done by the CPU for each entity and geometry until stage 4: picking, `TryGetRenderable` with its texture lookups, one row
  comparison per entity, and adding to the lists.

## Checking without captures or speed runs

The existing CPU code is the reference. Tests in `CodeWalker.WinForms.Tests/Direct3D12/` run on the software device (WARP) with the
debug layer on, without a window or game files:

| Check | How |
|---|---|
| Frustum and cascades | thousands of random boxes and spheres; same set as `Frustum` and the cascade test |
| LOD | random trees plus hand-made cases: missing children, unloaded siblings, null archetypes, edited ymaps, map view, each maximum LOD; same set as `RenderLodManager` |
| Occlusion | small scenes drawn with and without it must give the same picture |
| Materials | each shader family: every value in the row equals the constant the old path sets |
| Drawing | 64x64 pictures of small scenes, old path against new path |
| Lifetime | add, move, hide, remove and re-add at random; compare the tables read back with a CPU copy |
| Limits | full tables grow; too many commands never write past the buffer |

Comparisons within a tiny distance of a boundary may differ and are left out, since GPU rounding is not identical.

**What this cannot show:**

- **Speed.** No claim here is measured. Whether it is faster, on which GPUs, and by how much stays unknown until someone runs it.
- Behaviour of real AMD, Intel and NVIDIA drivers; WARP is forgiving.
- That real game scenes look the same. The tests cover the rules, not every asset. You would notice first, in normal use.
- Video memory use and stutter while flying.

A debug option can run both selections on a live scene and log entities on which they disagree. It takes no pictures or
timings, and is the best check for stage 4. It would be a debugging aid for that stage, not a way to choose the path.

## Risks

| Risk | Answer |
|---|---|
| A material rule is lost in stage 3 (tint, weapon, wetness, decal modes) | one shader family per commit; unknown shaders fall back to the old path |
| LOD differs from today, so models double up or vanish | the CPU version stays as the test reference; live comparison option |
| A GPU fault now takes down the whole device instead of one draw | bounds checks in the shaders, debug layer in tests, slot reuse only after the fence |
| Stale rows after an edit or unload | one owner per table; caches must report every release to `GpuScene` |
| Two draw paths to maintain | stage 8 removes the old world path; the viewers' path has to stay anyway |
| Slower on some hardware: many tiny indirect draws | grouping and instancing; no toggle, so rollback is by git commit until stage 8 |
| Video memory: tables add tens of MB per world window, and nothing is evicted automatically | tables count towards the cache budget from the migration plan |

## Decisions

| # | Question | Decision |
|---|---|---|
| 1 | May the world view require binding tier 2? Older GPUs would keep only the viewers | **yes, decided by the owner**: old GPUs need no support |
| 2 | Shader Model 5.1 now, or 6.6 with a new compiler and higher requirements? | **5.1** (default, not objected to) |
| 3 | Should objects outside the view cast shadows? Today they do not, so shadows vanish when you turn. More correct, more GPU work | **yes, decided by the owner**, as its own stage 7 |
| 4 | Should distant models use their medium and low versions? The world view always draws the high one today (`Renderer.cs:3999`) | **no** (default, not objected to); an editor should show the full model |
| 5 | Leave skeletons, particle simulation, water and hair on the CPU-driven path? | **yes, decided by the owner**: they stay as they are |
| 6 | When is the old world path removed? | **after you have used the new one in normal work and say so.** Until then it is internal code without a toggle (**decided by the owner**, 2026-12-30); rollback is by git commit |

## Sources

- [Resource binding tiers](https://learn.microsoft.com/en-us/windows/win32/direct3d12/hardware-support)
- [Resource binding in HLSL 5.1](https://learn.microsoft.com/en-us/windows/win32/direct3d12/resource-binding-in-hlsl)
- [Indirect drawing](https://learn.microsoft.com/en-us/windows/win32/direct3d12/indirect-drawing)
- [Compiler flags and the 5.1 deprecation](https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/d3dcompile-constants)
- [Shader Model 6.6 dynamic resources](https://microsoft.github.io/DirectX-Specs/d3d/HLSL_SM_6_6_DynamicResources.html)
- [Shader models in the software device](https://devblogs.microsoft.com/directx/announcing-warp-preview-with-shader-model-6-7-support/)
- Vortice 3.8.3: `ExecuteIndirect`, `CreateCommandSignature` and the argument types were checked in the installed package.
