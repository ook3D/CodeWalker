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

Occlusion draws the depth of what was visible last frame into a target of its own, builds a depth pyramid from that, tests everything
against it and then draws one list, see the stage 5 plan. Nothing pops in late. Depth is reversed (`ShaderManager.cs:254`), so the
pyramid keeps the smallest value, taken over all samples when 4x MSAA is on.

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
| 5 | **Occlusion.** Depth pyramid from the depth of last frame's visible meshes | `GpuScene/`, `ShaderManager.cs`, new shaders | nothing visible may be culled | less GPU work in streets and interiors |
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
- Off-screen checks run on the RTX 5080 and the integrated AMD GPU. An AMD driver ran only the first of several dispatches in one `ExecuteIndirect`
  call, so there is one dispatch per call. Draws are not affected.
- The software device, which some tests use, reads constants for shader threads that have already ended, up to 64 KB behind the start
  of the buffer, and is lost if there is no memory. The frame constants therefore always get 64 KB. It is no concern of real GPUs.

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
- **Rounding.** The drivers of real cards optimise the two versions of a pixel shader
  differently: in the G-buffer a few samples differ by one step of 255, in forward HDR many by less than one step. Depth is equal.
- Still done by the CPU for each entity and geometry until stage 4: picking, `TryGetRenderable` with its texture lookups, one row
  comparison per entity, and adding to the lists.

### Stage 4 plan

Written 2026-12-31 from the code at ee46f04, before any product code. "Walk" is `RenderLodManager.Update` followed by the loop in
`RenderWorld`.

**Decided first: the stored distance.** The walk only writes `ent.Distance` where a LOD test needs it
(`Renderer.cs:5096`, `:5238`, `:5250`). When a parent is inside its child LOD distance, or an earlier sibling is in range, the
children keep the number of some earlier frame, or 0. Interior entities always have 0. A test with three children 5, 20 and 40 m
away, seen from the same place after three different approaches, had stored 0/0/0, 65/0/0 and 65/270/290. Two things use the number:
the back-to-front order of the forward-alpha list (`ShaderManager.cs:1268`: fences, glass and cloth in bucket 1 or 7) and the 3 km
limit for shadow casters (`:1093`, `GpuScene.cs:360`). Today's result therefore depends on the way the camera came, and neither a
GPU pass nor a walk over a part of the tree can repeat it. **The owner chose A on 2026-12-31**, for every drawn entity on both
paths, interiors included. Map view keeps its one distance for all, and the prefetch reads the current distance too.

| Option | Picture | Cost |
|---|---|---|
| **A. Work the distance out for each drawn entity, on both paths (chosen)** | overlapping fences and glass blend in the right order; shadows near the 3 km limit no longer depend on the route | none |
| B. Keep the full walk on the CPU for the numbers | as today | the walk stays, so most of stage 4 is lost |
| C. Always 0 for children | repeatable, but alpha is never sorted | none |

**Order.** What is drawn last wins, so the GPU needs the order of the walk without walking.

- The CPU keeps one *order list* of all entities in the tree: root entities as the dictionary lists them (freed places are used
  again, last first), children in list order, depth first. Then come interiors per MLO in walk order (entities, then entity sets),
  then space entities. It is stored in pages of 256 places that split when full.
- `LodManagerAddChild`, `LodManagerRemoveChild`, the root list and `SortDrawOrder` are the only places that change it. A ymap that
  streams in or out costs its own entities, not the scene: one insertion each, plus the pages touched. A model that arrives costs
  its rows and one count per page that uses it.
- On the GPU: visible flags, a prefix sum over the places, one item per visible entity and mesh, a stable radix sort by draw list,
  then the commands. All steps keep the order. Copies of a mesh are not merged.
- A draw list is a batch, split where a special object lies between. The CPU knows how many items each can have at most (resident
  meshes per page), so every list has a fixed place in the command buffer; the count comes from the GPU.
- Mixed vertex formats must not split lists when the CPU does not know what is visible. So there is **one pipeline per family**:
  each vertex attribute gets its own vertex buffer slot, the command sets the addresses and strides, and the input assembler converts
  the same bytes as now. A flag per attribute selects the fixed value of the present 24 variants where a mesh has none.
- A parent drawn for a missing sibling comes right after its first visible child, as now: the GPU takes the lowest place among the
  children (`InterlockedMin`) and puts the parent's items behind it.

**Rules.** The passes are those of "Choosing what to draw", with these details from the code:

| Rule | Where it is decided |
|---|---|
| children replace a parent only with count > 0 and count >= `numChildren`, so partly connected and empty lists do not | CPU, one bit when the list changes |
| own distance <= `ChildLodDist` x multiplier, or any child within its own `LodDist` x multiplier | GPU; map view uses one distance for all |
| only roots are tested against their own `LodDist` | GPU |
| maximum LOD: roots skipped below it, children not opened at it | GPU, level in the row |
| view: box, or box of the lights; map view without front clip; interiors not culled in map view and orthographic | GPU, same operations as `Frustum` |
| null archetype, timed archetype, shadow and reflection proxies | static bits in the row; hours as a 24 bit mask |
| scripted ymaps, hour and weather of ymaps, hidden map | CPU, per ymap, as now |
| hidden entities (cutscenes) | small list per frame, mapped to rows |
| interiors: setting, MLO visible, entity set visible or forced | CPU, one bit per MLO and set |
| parent drawn while a sibling with an archetype is not ready | GPU, from the ready bit of the archetype; no view test, as now |
| models with missing textures | ready bit; same condition as `GetArchetypeRenderable` |

**Special entities** keep the CPU's choice in the same frame: animated and UV-animated models, cloth, skinned vertices, hair, water,
cable, fur, forward-alpha, unknown shaders, models of the selected object, HD lights (box of the lights included), particle effects, MLOs
and space entities. Each entity counts the special ones below it. The CPU walks only the branches that have any, with the unchanged
functions, and sends its results along (branch open, entity visible); the GPU uses them instead of its own. So one frame never
has two opinions about an entity, not even through rounding. Normal meshes of a special entity are still drawn by the GPU.

What cannot be done that way chooses on the CPU for the whole frame, as in stage 3, without a message: display of bounds, collision
meshes and skeletons for everything in view, the extension selection modes, and an entity that is in the tree twice.

**Everyone else who uses the results of the walk**

| Consumer | Gets |
|---|---|
| picking in entity mode | asks when needed, same frame: pages whose bounds the ray hits, then the exact rule for the candidates; same sort and first hit |
| box selection | one full CPU walk when the box is released |
| interior collisions and lighting, HD lights, HD/LOD light swap, particle effects | same frame, from the special entities |
| `VisibleYmaps`, grass, car generators, LOD lights, path and bounds overlays, project window | no change |
| depth range of the shadow cascades | the GPU reduces the casters' bounds and writes near, far and the constants in the same frame. This replaces the late readback above; only rounding differs. The layer needs a constant buffer that the GPU can write |
| "LOD parent stuck" report | CPU, for the incomplete parents only |
| status text counts | readback, 2-3 frames late |
| old-path fallback | full CPU walk in the same frame |

**Changes.** Entities report instead of being compared.

- `YmapEntityDef` gets `Changed()`: the first report puts the entity into a queue of its scene, further ones do nothing, any thread may
  call it. The render thread empties the queue at the start of the frame, so an edit shows in the frame it is drawn.
- Properties (position, rotation, scale, archetype, parent, lights, extensions) report by themselves. Public fields (`LodDist`,
  `ChildLodDist`, bounds, `_CEntityDef`) have writers in `YmapFile`, the entity and LOD hierarchy panels, the weapon and cutscene code. A
  test reads the compiled program, as `GpuChangeTests` does, and fails for a writer without a report, also inside `_CEntityDef`.
- Tree changes, archetype swaps from project files, MLO entity sets and reloaded ymaps come through the same queue. Settings are frame
  constants.

**Loading and keeping.**

- The archetype row holds the ready bit. Loading or unloading a model or texture changes it at once, so what arrives is drawn in the
  same frame as today. The CPU polls only archetypes that are needed and not ready.
- The GPU reports "needed" and "needed soon" per archetype, read 2-3 frames later without waiting. New ones are requested; all are
  touched in rotation, each at least every 0.4 of the cache time, and every frame if that time is very short. "Needed soon" replaces the
  prefetch list with the same limit per frame. What leaves the set is not requested again.
- Before the render thread unloads something, the CPU applies the exact rule to its users with the camera of the last frame. If one was
  visible, it stays. So a late report cannot remove anything in view.
- Unloading a texture tells the scene which meshes used it, before its descriptor is free.

**What will differ from today**

1. The distance (option A).
2. Loading of a model that was neither visible nor "soon" starts 2-3 frames later, as already accepted in this design. Drawing it does not.
3. Batches with a new shader name join when their first model is ready, not when it is first seen. This can change which of two
   surfaces in the same place wins if they have different shaders; it already depends on the route today. Both paths use the same rule.
4. Counts in the status text are 2-3 frames late.
5. An entity whose model has no lights gets an empty list of them, once the model was searched. The view test took that for lights in a
   point at the origin of the world, so near the origin everything drawn before counted as in view. Now only a list with lights in it
   counts, by one rule for the walk, interiors and the GPU (`YmapEntityDef.HasLights`; the coordinator's decision, 2026-12-31). So near
   the origin objects out of view lose the shadows that they only cast by accident. Stage 7 brings shadows from out of view back on
   purpose, and everywhere.

**Found on the way: root signatures and AMD.** Compute shaders of this stage read up to 10 tables and write up to 8. When the draws of
the shadows got the same larger root signature (42 numbers instead of 26), 17 tests hung AMD's integrated GPU; the debug layer and
the RTX 5080 saw nothing. All that hung draw shadows with textures. The two that passed draw shadows through the same commands without
any. The rest of the draw is as in stage 3: commands, states and barriers are the same code, and the rows, 8 bytes longer, had passed
on AMD before. With the old layout back for draws, and the large one for compute only, all pass. This proves which change caused it. It
does not prove what the driver does wrong. It fits that a root signature that does not fit the registers lies in memory, which the driver
has to write again for each command that changes root arguments, and that the pointer to the textures, the last argument, got lost there.
So: draws made by the GPU keep a small layout (a test checks 26 and 18 numbers), with what commands change in front.

The owner also decided on 2026-12-31 that `ProjectForm.GetVisibleYmaps` belongs to this stage: its loop over all entities of the
active ymaps runs only for what changed.

**How much stays on the CPU.** In the existing city measurement about 9 in 10 of the 516 visible entities are LOD, SLOD or plants by
name. That suggests few special ones but does not prove it: the number of specials was not recorded. Interiors and night scenes have more
lights and so more special entities. There, only the branches with lights are walked.

**Order of work.** (1) Reports, persistent rows and order list, while the CPU still chooses; (2) one pipeline per family; (3) choice on the
GPU with special entities; (4) picking, shadow range, readback and caches; (5) remove the comparisons per frame; (6)
`ProjectForm.GetVisibleYmaps` works on changes. Each step passes all tests on its own and can be committed. There is no live comparison
option; comparing the two choices is for tests only.

### Stage 4 as built

Follows the plan above. What is worth knowing, and what came out differently:

- **Who decides.** For all normal entities the GPU decides the LOD, the view, the time of day, proxies, hidden entities, whether a
  parent stands in for children that are still loading, and the order; it writes the draw commands, the shadow lists and the depth range
  of the cascades. The files are `GpuWorld*.cs`, `WorldTree.cs`, `DrawOrder.cs`, `WorldRows.cs` and `RendererWorld.cs`; the shaders are
  `GpuWorld*CS`, `GpuSort*CS` and `GpuScanCS`.
- **What the CPU does in a still frame:** walk the branches with special entities, touch the models in turn (at least 32 per frame, or as
  many as the cache time needs), look at 64 incomplete parents for the "LOD parent stuck" report, and build the draw lists from counts per
  batch and page. A test counts the entities it looks at: with 200 or 4000 normal ones beside 7 special ones the number is the same, and
  no normal model is compared with its rows.
- **Reports.** `NotifyChanged()` on entities and archetypes puts them into a queue once; any thread may call it. Without a world view it is
  one null check. `GpuChangeTests` reads the compiled program and names any method that writes to a field the scene looks at and does
  not report it afterwards. Elements of arrays are not covered by that test.
- **The comparisons per frame** (step 5) are gone wherever the GPU picks. They remain for the frames in which the CPU picks, because the
  entities are submitted one by one there.
- **The CPU still picks the whole frame**, without a message, for bounds, collision meshes or skeletons of everything in view, the two
  extension selection modes, an entity that is in the tree twice or belongs to another view, more than about a million resident meshes
  (copies counted), more than 4095 draw lists, or more than about two million commands.
- **The project window** (step 6). `ProjectArchetypes` looks at the entities of a ymap only if that is new in the view, has another list of
  entities, had an archetype or its name changed (`YmapFile.ArchetypeChanges`), or if other archetypes are known
  (`GameFileCache.ArchetypesVersion`). The name of an archetype in a ytyp was never part of the lookup and is not now. The small loop over
  MLO instances still runs in each frame. Swaps show in the same frame as before. It uses no lock but the one it had.
- **Picking with the mouse** asks for what lies under the ray. Of entities at exactly the same distance the first one drawn is hit now;
  before, that was left to the sort. The box selection waits for the frame that is being drawn.
- **Unloading.** Before the caches free a model or texture, the exact rule is applied to its users with the camera of the frame that was
  just drawn. The report of the GPU is not involved, so it may be as late as it likes.
- **Shadows** differ from the CPU path only by rounding of the depth range: less than 1e-5 of the depth in all tests on
  both GPUs.
- **Objects submitted before the world** (props, vehicles and weapons of a cutscene) become normal CPU objects in a frame in which the GPU
  picks, because the GPU only culls shadows of what is in the world tree. The CPU then draws their shadows as well. In all other frames
  they take the way of stages 1 to 3. Either way each of them casts one shadow.
- **Interiors without visible contents** keep a page of the draw order. The entries of a new or freed page say "nothing".
- **Many roots coming back at once** are put into the tree in the order of the root list, in one pass.
- **Locks.** The tree reads the entity lists of ymaps, interiors and entity sets while a frame is drawn, so whoever changes one takes
  `RenderSyncRoot` first and `ProjectSyncRoot` after it, never the other way round. `WhoeverChangesAListOfEntitiesWaitsForTheFrame` reads
  the compiled program and names every caller that does not.
- **After a failure** the CPU path takes over for the rest of the session. The tree and all lists that belong to the GPU's choice are
  released at once.
- **Known, and the same on both paths:** if two entities of a ymap are removed before the next frame, the hierarchy only hears of the
  second. A first one without a parent stays visible. If it had children, the CPU also picks from then on, because they are in the tree
  twice.
- **If a list were too short** (the CPU works out the greatest possible size), the GPU leaves the rest out, never writes past the end, and
  the CPU takes over when it reads that 2-3 frames later. This is a safety net: nothing is known that leads to it.
- **Command memory** follows the resident meshes, not the visible ones: 172 bytes for each mesh of each loaded entity, more where a batch is
  cut by special objects.
- **The map view** still has one loop over the entities on the CPU, in `RenderWorldAdjustMapViewCamera`. It was left as it is.
- **A fault that was already there** came up in the tests: ordinary constants could lie at the very end of an upload page, where the
  software device reads past them. Each page has 64 KB behind it now.

### Stage 5 plan

Written 2026-12-31 from the code at db2e026, before any product code.

**1. Order: a depth pass of its own, no two rounds.** After the GPU has listed the meshes of the frame, and before it sorts them:

1. *Occluders*: those of this frame's meshes that were visible in the last frame and are fit for it (point 2) get draw commands.
2. They are drawn without a pixel shader into a depth target of their own, with this frame's camera and transforms, the vertex shaders,
   raster state, size, sample count and viewport of the main pass.
3. A compute shader builds the pyramid: the smallest (farthest) depth of every 4x4 pixels over all samples, then of 2x2 of these, and
   so on.
4. The box of every listed mesh is tested. A hidden one loses its key, so the sort leaves it out. What was visible is noted for the next frame.
5. Sort, commands and all passes stay those of stage 4.

What is left keeps its order, so what wins on coplanar surfaces cannot change. Two rounds would draw a surface first or last
depending on whether it was visible one frame ago, and would split decals and glass from what they lie on. *Why it is safe:* every
occluder is in the list of the main pass too, so the final depth is at least as near as the occlusion depth at every sample, and
what is strictly behind that everywhere cannot show. An old list of visible meshes only means fewer or useless occluders.

*Cost:* the vertices of the occluders a second time, their depth, about 12 small dispatches, and a depth target (33 MB at 1080p with
4x MSAA). An occluder has to cover at least 1/1000 of the view and two pixels per triangle, and there are at most 4096 per vertex
shader, so the work is bounded by the size of the view and not by the world. Estimate: 0.1-0.2 ms on the RTX 5080 at 1080p. It saves
vertices, pixels and overdraw of all that is behind walls; terrain is drawn first today, so all of it that a building covers is shaded
for nothing. In open country little is hidden and it may cost slightly more than it saves. Not measured.

**2. Occluders.** Normal meshes in the opaque bucket (0) of the families Basic and Terrain, without wind. They are drawn with back-face
culling and an alpha of exactly 1 and never drop a pixel. Terrain takes its alpha from its colour textures, so it counts only if all
of these are solid, which the loader finds out from the compressed blocks. Not used: cutouts, trees, cloth, decals, alpha, glass,
anything with wind, bones, cloth simulation or animation, and what is drawn by the CPU.

*Order and blending:* a mesh H that is drawn before a half transparent X in front of it shines through X today, even if a wall drawn later
stands between them. All occluders come first in the frame, before everything half transparent, except terrain with holes in its
alpha. While such terrain is loaded, terrain is not tested. So the picture is the same there as well.

Occlusion rests in wireframe and in all render modes but the normal one.

**3. The test.** The loader computes a box from the actual vertices of each mesh, so wrong bounds in a file do not matter. If an index
points past the vertices or a number is not finite, the mesh is never hidden. The eight corners take the way of the vertex shader
(part transform, scale, orientation, position minus camera, the same jittered matrix). A corner behind or before the near plane:
visible. The rectangle is widened by a pixel on each side, clipped to the viewport, and looked up in the finest level where it
covers at most 4x4 cells. Cells at the right and lower edge cover what is there. Hidden means that the nearest corner, moved nearer by a
rounding margin, is still strictly behind the farthest depth. Coplanar is visible. The same formula holds for orthographic and map
view. Wind: the box grows by the most that the formula in the vertex shader can move a vertex (Basic and trees). Tree billboards turn
with the camera and are never hidden. Grass is not in the world tables. What is wholly outside of the view is dropped as well.

**4. What does not depend on it.** LOD, parents standing in for children, needed models, eviction and shadows work from the states and
the list before the test. Picking and box select ask the CPU (stage 4). Special entities stay on the CPU, neither occluders nor
tested.

**5. Changes.** The visible bits are one word per entity slot, a bit per mesh number modulo 32. After a teleport, a cut, an edit, or a
reused slot they are wrong at worst, which costs speed for a frame. The first frame has no occluders and hides nothing. The depth
target follows the size and the sample count of the main one. Each window has its own. A lost device takes them with the scene. Any
failure goes the way of stage 4: the CPU takes over.

**6. Counts.** Meshes drawn are counted after the test, so the status shows what is really drawn, without hidden meshes.

### Stage 5 as built

Follows the plan above. What is worth knowing:

- **Files.** `GpuWorldOcclusion.cs`, `VertexBounds.cs`, `TextureFormats.IsSolid`; the shaders `GpuWorldOccludersCS`, `GpuWorldDepthCS`,
  `GpuWorldDepthMSCS`, `GpuWorldPyramidCS` and `GpuWorldOcclusionCS`, with `GpuOcclusion.hlsli` and `GpuWorldDepth.hlsli`. No shader that
  existed before has changed, and the layouts for draws have not either. The layout for compute shaders got a table of textures at its end.
- **Never hidden:** distant trees that turn to the camera (`trees_lod2`), meshes with an index past their vertices or a position that is
  not a number, whatever reaches the plane of the camera, everything that the CPU draws (skeletons, animated and selected objects, cloth,
  cables, hair, props of a cutscene), and grass. All else can be hidden, also decals, glass and trees in the wind.
- **Nothing hides behind** cutouts, trees, decals, alpha, glass, anything outside of bucket 0, anything in the wind, terrain with holes in the
  alpha of a colour texture or with one that is not known to be solid (such as BC7 and uncompressed ones), what the CPU draws, and what covers
  less than 1/1000 of the view or two pixels per triangle.
- **Terrain is not tested while terrain with holes in its alpha is loaded**, anywhere, or while the CPU draws terrain. That is the one case in
  which something would have shone through. If the ground textures of the game turn out to have such an alpha, terrain is never
  hidden and hides nothing. This costs speed only. It cannot be seen in the tests, which use no game files.
- **What is out of the view** although its entity reaches into it is dropped as well, also in the first frame.
- **The first frame** after a start, a jump or a resize draws more. It is never wrong, so nothing waits for the depth of an older frame.
- **Counts.** The number of meshes in the status is that of the meshes drawn. As before it is some frames old.
- **Memory.** 48 bytes per mesh, 4 bytes per entity, 1.4 MB for commands, and 4 bytes per sample of the view for the depth.
- **The margin for rounding** is 1e-5 of the depth. Something that is behind a wall by less than that part of its distance is drawn.
- **Known, and older than this stage:** the views without perspective (front, side) only show entities that touch the middle axis of
  the view, on both paths, because `Frustum.ContainsAABBNoClip` leaves out the distance of its planes. The map view is not affected.

*Tests* (`GpuOcclusionTests.cs`): each frame is drawn as the program does and once more with all that is hidden; colours, all G-buffers and
depth have to be the same to the last bit, and so do shadows and the models that are asked for. For each mesh the decision of the GPU is
compared with one worked out on the CPU from the samples of the depth, and the pyramid has to be exactly the same. Moving meshes have to stay
in the box that the test assumes. The older tests that compare whole worlds with the CPU path run with occlusion on, half of the
random ones with it off, so that every single mesh is still compared.

### Stage 6 plan

Written 2026-12-31 from the code at cf60d88, before any product code.

**1. Drawing.** The states, the pixel shaders for grass and LOD lights and the root signature of the old path stay. New is one command
shape with nothing but the arguments of an indexed draw: no root arguments, one command per call, no count. So neither of the two
known problems of the AMD driver applies.

**2. Lists that keep the order.** A batch of grass or a buffer of lights is a *job*, cut into groups of 64. Four steps after the world
was chosen (and before the shadows):

1. *Mark*, a dispatch per job, which can all run at the same time: tests 64 instances and writes 64 bits and their number.
2. *Sum* over the numbers of all groups, with the sums of stage 4.
3. *Write*: the numbers of the visible grass instances, or copies of the visible lights, in the old order.
4. *Arguments* of all draws, in one dispatch.

There is room for 65,535 groups, about 4.2 million instances. What does not fit is drawn as today. The hiding depth of stage 5 is used
if it was made in this frame; otherwise only the view counts. Nothing is culled in wireframe.

**3. Grass.** Today's vertex shader neither culls nor fades by distance: `gLodFadeInstRange` is declared and never read, and the CPU
tests the distance per batch. That stays, because fading would change the picture. Culled are instances outside of the view, or
behind something. The bound is a sphere around the foot of the instance:

| Part | Most it can add |
|---|---|
| Mesh | R, the greatest distance of a vertex from the origin, times the scale that the shader computes for the instance |
| Tilt with the terrain | the shader keeps the untilted height and adds the tilt, so R times the length of the normal in x and y |
| Wind | R times the wind strength, with the cosine at its maximum |
| Camera pushing it aside | half a metre |
| Rounding | 1 cm and 1/100,000 of the distance |

The number of the instance selects its rotation, so a list of numbers is drawn and not a copy. That takes vertex shaders that look up the
number first, the same source otherwise. They exist for the four vertex types that grass can sensibly have; others, and meshes with unknown
bounds, go the old way. Grass is drawn after everything solid and is depth tested, so it may be tested against the hiding depth. It
hides nothing itself and casts no shadow, today and later. GrassFur is not touched.

**4. LOD lights.** Copies of the visible lights in the old order, drawn with the shaders of today, so sums cannot differ. Dropped are lights
that are off at this hour, that lie outside of the view, or whose whole volume is behind the nearest surface: every pixel there is
farther from the light than it reaches, and the shader returns zero. The volume is a sphere, the box around a cone, or the box around a
capsule, a little enlarged. A cone of more than 90 degrees, or axes that are not at right angles, count as a sphere around
everything. A light around the camera or across the near plane is tested against the sides of the view only. The same for all sample counts;
the matrix is the moved one of DLSS and FSR, and orthographic and map view have the same planes.

**5. HD and LOD lights change places.** The buffers hold all lights of a ymap. One that is off has no hours, which both the vertex
shader of today and the test understand. A change writes 4 bytes per light, in the frame in which the CPU decided. *Which* lights are off is
still decided by the code of today, with its rules for duplicate hashes, ymaps that come and go, and two windows. Edits, adding,
deleting and undo rebuild the buffers as today. So does a change to a ymap whose lights are not loaded yet, or whose list was exchanged.

**6. HD lights.** Their number is small and their places come from skeletons, so the CPU tests them against the view, with the padded
volumes that `LightVS` draws. Neighbours of the same kind without a texture become one draw, whose shaders read the lights from
a buffer. Lights with a projected texture stay single draws, because each binds its own. None has a shadow of its own, and time
flags are checked per light as today. The order stays.

**7. Distant lights stay.** One is a quad of a few pixels, and the test would cost what its four vertices do. Off screen or behind a
wall it costs no pixels today.

**8. The rest.** Grass and lights are in none of the counts of the status text, and picking works on data of the CPU. The arrays
that CPU tools read do not change. Buffers belong to the lists of the window or to the cached item, and are released through the
fence as all others. If something fails, grass and lights are drawn as today in the same frame.

*Cost:* per job a dispatch of a few groups, and about eight more. It saves the vertices of what cannot be seen: LOD lights are drawn
today for all loaded ymaps in all directions, and of a batch of grass a corner in view is enough. Not measured.

### Stage 6 as built

Follows the plan above, except for point 6. What is worth knowing:

- **Files.** `GpuCuller.cs` and `ViewPlanes.cs`; the shaders `GpuCullGrassCS`, `GpuCullLightsCS`, `GpuCullListCS`, `GpuCullCopyCS`,
  `GpuCullDrawsCS` and four vertex shaders `GrassVS_*`, which are the old source with a list in front. The pyramid test of stage 5 moved to
  `GpuPyramid.hlsli`, for both. No compiled shader that existed before has changed. `ShaderSourceTests` compiles all sources and compares them with
  the files in `Shaders`, because a source had changed once after it was compiled, and nobody noticed. The compilers of three Windows SDKs and that of
  Windows give the same bytes. `OutlineBlur*`, `OutlineMask*` and `TreeVS_*` are not in the shader project, and have to be compiled by hand (5_0).
- **Culled:** grass per instance and LOD lights per light, by the view and by what is in front; LOD lights also by the hour and the swap;
  lights of models by the view, on the CPU.
- **Not culled one by one:** distant lights (coronas), GrassFur, grass with other vertices or with positions that are not numbers, and what
  is beyond 4.2 million instances. Nothing is culled in wireframe. Nothing is tested against what is in front if the CPU picks the
  world in that frame (some displays need that).
- **Lights of models are still one draw each.** Drawing neighbours together was built and taken out again: the shader that reads them from a
  buffer gave the same bits on the RTX 5080, but on the AMD GPU without multisampling a few percent of
  the lit pixels were different by up to 0.024 % of their brightness. A tolerance would only have saved draws that the view test mostly removes anyway.
- **What a light reaches** is what the pixel shader can light at all, not the volume that is drawn, which is up to 6 % larger. For a
  capsule it is a box along the axes of the world, which is larger than needed if the capsule lies across them.
- **Distance.** Grass does not fade or end per instance, as before; the shader has the values for it but does not read them.
- **HD and LOD swap.** `RenderableLODLights` keeps its buffers and writes the 4 bytes with the hours of a light. More than 64 changes in one
  buffer are written as one range. It is built again if a light was edited, added or deleted, as before. The writes go into the list of uploads,
  which runs ahead of the frame and after the one before (`Device.QueueUpdate`). So they have to come before the lights are drawn in a frame, as they do.
- **Counts.** Neither grass nor lights are in the status text, so nothing there has changed. Nothing comes a frame late.
- **Memory.** The lights are in the blocks of 16 MB that all small buffers share, and take the 80 bytes each that the cache counts. A buffer that
  shaders write would have been at least 64 KB, for a few lights as well. The lights that are drawn are copied to one buffer for all maps, with
  room for the lights of all maps in view (80 bytes each, up to 63 more per type and map, and then the next power of two). 4 bytes per
  instance of the grass in view, and 16 per 64 instances or lights. These tables are in the figure for the graphics memory, but not in that of the cache.
- **What is not a number** counts as in the view, for the CPU and for the shader.
- **Known, and older than this stage:** (1) If the map with LOD lights goes away while the light of the model is on, nobody finds the
  LOD light when that goes off. If the map was kept in memory, it stays dark when it is back, until the lamp was near and gone once more. (2) The project window
  does not update the picture after the last LOD light of a map was deleted.

*Tests* (`GpuCullTests.cs`, `LightSwapTests.cs`): pictures, G-buffers and depth against the old path and against the new one with
everything drawn, to the last bit on both GPUs, at the origin and at 3000 to 8000 units from it; the lists against the CPU, in their
order; grass stays in its sphere and light in its volume, from the depth of the picture; swaps frame by frame against buffers that are
built again each time, with edits and maps that come and go; 200 maps with a few lights each, and what they take.
To save time, the rig keeps the driver's files loaded between test devices, and a world keeps its reading shaders.

## Checking without captures or speed runs

The existing CPU code is the reference. Tests in `CodeWalker.WinForms.Tests/Direct3D12/` run on the RTX 5080 and the integrated AMD GPU
with the debug layer on, without a window or game files. The owner decided on 2026-12-31 that the software device (WARP) is not a GPU:
what passes there proves nothing, and it is ignored as a target. It keeps two uses, to protect the screen of the owner: faults made on
purpose, and one short first run of a new or changed shader or layout before that goes to real hardware. Tests of rules on the CPU that
only need some device may use it as well.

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
- Behaviour of other GPUs and drivers than the two it was tested on, and of any Intel GPU.
- That real game scenes look the same. The tests cover the rules, not every asset. You would notice first, in normal use.
- Video memory use and stutter while flying.

Both selections are compared in tests only; there is no option for it in the program (decided for stage 4).

## Risks

| Risk | Answer |
|---|---|
| A material rule is lost in stage 3 (tint, weapon, wetness, decal modes) | one shader family per commit; unknown shaders fall back to the old path |
| LOD differs from today, so models double up or vanish | the CPU version stays as the test reference |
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
| 7 | The stored distance depends on the route of the camera. Which one counts? | **the current one, for every drawn entity on both paths, decided by the owner** (2026-12-31) |
| 8 | Does the loop of the project window over all entities belong to stage 4? | **yes, decided by the owner** (2026-12-31), as its last step |

## Sources

- [Resource binding tiers](https://learn.microsoft.com/en-us/windows/win32/direct3d12/hardware-support)
- [Resource binding in HLSL 5.1](https://learn.microsoft.com/en-us/windows/win32/direct3d12/resource-binding-in-hlsl)
- [Indirect drawing](https://learn.microsoft.com/en-us/windows/win32/direct3d12/indirect-drawing)
- [Compiler flags and the 5.1 deprecation](https://learn.microsoft.com/en-us/windows/win32/direct3dhlsl/d3dcompile-constants)
- [Shader Model 6.6 dynamic resources](https://microsoft.github.io/DirectX-Specs/d3d/HLSL_SM_6_6_DynamicResources.html)
- [Shader models in the software device](https://devblogs.microsoft.com/directx/announcing-warp-preview-with-shader-model-6-7-support/)
- Vortice 3.8.3: `ExecuteIndirect`, `CreateCommandSignature` and the argument types were checked in the installed package.
