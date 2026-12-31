using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;
using Matrix = SharpDX.Matrix;
using Vector4 = SharpDX.Vector4;

namespace CodeWalker.Rendering
{
    // The world view. The CPU keeps lists of what to draw in the batches, in the order in which it is drawn. A compute
    // shader turns them into commands, and the passes run these.
    internal sealed partial class GpuScene
    {
        private readonly ShaderManager shaders;
        private readonly IndirectShader drawShader = Load(ShaderKind.Compute, "GpuDrawCommandsCS");
        private readonly InputLayoutCore vertices;
        private readonly List<GpuMesh> replaced = [];
        private readonly List<ItemRow> draws = [];
        /// <summary>For the forward shaders without a shadow map, which expect one that compares even if they do not use it.</summary>
        private SamplerState? comparison;

        private GpuInstance?[] entityOwners = new GpuInstance?[64];
        private GpuMesh?[] meshOwners = new GpuMesh?[64];

        private Buffer? drawCommands;
        private ShaderResourceView? shadowView;
        private int shadowSlot;

        // the pass that is being drawn
        private bool passOpen;
        private GpuMaterial passMaterial;
        private D12.ID3D12GraphicsCommandList? passList;
        private D12.ID3D12PipelineState? passPipeline;

        // Constants that all passes of a frame share, as long as nothing was submitted in between.
        private ulong constantsFence;
        private ulong viewAddress;
        private ulong shadowAddress;
        private ulong passAddress;
        private readonly ulong[] lightAddresses = new ulong[4];

        internal Buffer? DrawCommands => drawCommands;

        // ---- what is drawn ----

        /// <summary>Adds a geometry of an entity to the batch of its shader.</summary>
        /// <returns>False if the old path has to draw it.</returns>
        public bool TryDraw(GpuInstance instance, RenderableGeometry geometry)
        {
            if (!instance.IsDrawn || geometry.GpuMesh is not { Shape: { } shape } mesh || mesh.Model != instance.Model || !mesh.IsCurrent || !instance.Model.Renderable.GpuEligible)
            {
                return false;
            }
            if (mesh.Batch is not { Removed: false } batch)
            {
                mesh.Batch = batch = shaders.GetBatch(mesh.Bucket, new ShaderKey { ShaderName = mesh.ShaderName, ShaderFile = mesh.ShaderFile });
            }
            batch.AddDraw(new ItemRow { Entity = (uint)instance.Slot, Mesh = (uint)mesh.Slot }, shape);
            mesh.LastFrame = frame;
            return true;
        }

        /// <summary>What the old path needs to draw the same thing.</summary>
        public RenderableGeometryInst GetGeometry(ItemRow draw)
        {
            if (entityOwners[draw.Entity] is not { } instance || meshOwners[draw.Mesh] is not { } mesh)
            {
                return new RenderableGeometryInst { Geom = nothing }; // unloaded since then
            }
            var result = new RenderableGeometryInst { Geom = mesh.Geometry, Inst = instance.Inst };
            result.Inst.GpuInstance = instance;
            return result;
        }
        private static readonly RenderableGeometry nothing = new();

        // The mesh was given to a batch this frame and cannot be drawn that way any more.
        private void Replace(GpuMesh mesh)
        {
            replaced.Add(mesh);
        }

        private void ForgetReplaced()
        {
            foreach (var mesh in replaced)
            {
                if (meshOwners[mesh.Slot] == mesh && mesh.Geometry.GpuMesh != mesh)
                {
                    meshOwners[mesh.Slot] = null;
                }
            }
            replaced.Clear();
        }

        /// <summary>The same as the shader classes set for the old path, but for what is the entity's.</summary>
        private bool UpdateConstants(GpuMesh mesh, RenderableModel part)
        {
            var geometry = mesh.Geometry;
            GeometryTextures views = default;
            MaterialConstants row = default;
            switch (mesh.Shape!.Material)
            {
                case GpuMaterial.Basic:
                    row.TintHeight = shaders.Basic.GetGeomVars(geometry, mesh.IsDecal, false, ref row.Basic, ref row.BasicVertex, ref views);
                    row.TintWraps = geometry.IsFragment ? 1u : 0;
                    row.Basic.InteriorFlags = Vector4.UnitX; // if the entity is inside one
                    break;
                case GpuMaterial.Terrain:
                    row.TintHeight = shaders.Terrain.GetGeomVars(geometry, ref row.Terrain, ref row.TerrainVertex, ref views);
                    row.TintWraps = 1;
                    break;
                case GpuMaterial.Trees:
                {
                    TreeShaderVSWindVars wind = default;
                    shaders.Trees.GetGeomVars(geometry, ref row.Basic, ref row.TreeVertex, ref wind, ref views);
                    row.TreeGlobalParams = wind.umGlobalParams;
                    row.TreeWindParams = wind.WindGlobalParams;
                    break;
                }
                default:
                {
                    TreesLodShaderVSWindVars wind = default;
                    TreesLodShader.GetGeomVars(geometry, ref row.TreesLod, ref row.TreesLodVertex, ref wind, ref views);
                    row.TreesLodGlobalParams = wind.umGlobalParams;
                    row.TreesLodWindParams = wind.WindGlobalParams;
                    break;
                }
            }
            row.PixelTextures = mesh.Constants.PixelTextures;
            row.TintTexture = mesh.Constants.TintTexture;
            for (var i = 0; i < GeometryTextures.Length; i++)
            {
                if (views[i] == mesh.Textures[i])
                {
                    continue;
                }
                if (!Replace(ref mesh.Textures[i], views[i]))
                {
                    return false;
                }
                var number = views[i] is { } view ? (uint)textures[view].Slot : TextureSlots.None;
                if (i == GeometryTextures.TintPalette)
                {
                    row.TintTexture = number;
                }
                else
                {
                    row.PixelTextures[i] = number;
                }
            }
            row.Vertex = mesh.Vertices.Flags;
            if (part.UseTransform)
            {
                row.Vertex |= VertexFlags.Transform;
                row.Transform = Matrix.Transpose(part.Transform);
            }
            mesh.Constants = row;
            return true;
        }

        // ---- commands ----

        /// <summary>Writes a command for each draw in the batches, in the same order. Nothing may be added to them afterwards.</summary>
        /// <param name="view">What the entities are tested against that the CPU found in there.</param>
        public void BuildCommands(DeviceContext context, List<ShaderRenderBucket> buckets, Frustum view)
        {
            constantsFence = 0;
            draws.Clear();
            foreach (var bucket in buckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    batch.FirstCommand = draws.Count;
                    draws.AddRange(CollectionsMarshal.AsSpan(batch.Draws));
                }
            }
            if (draws.Count == 0)
            {
                return;
            }

            var list = context.BeginExplicit(); // first, because it may submit, and constants last for one submission
            entities.Upload(context);
            entityDraws.Upload(context);
            meshes.Upload(context);
            constants.Upload(context);
            if (SizeOf(drawCommands) < (long)draws.Count * IndirectCommands.MaterialDrawStride)
            {
                Ensure(ref drawCommands, (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(1024, draws.Count)), IndirectCommands.MaterialDrawStride);
            }
            var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(draws));
            bytes.CopyTo(context.AllocateConstants(bytes.Length, out var drawAddress));
            var row = new DrawFrameRow
            {
                Plane0 = GetPlane(view, 0),
                Plane1 = GetPlane(view, 1),
                Plane2 = GetPlane(view, 2),
                Plane3 = GetPlane(view, 3),
                Plane4 = GetPlane(view, 4),
                FrustumPosition = view.Position,
                DrawCount = draws.Count,
                Materials = constants.Buffer.BufferCore.Address,
                MaterialSize = Unsafe.SizeOf<MaterialConstants>(),
                EntityCount = entities.Count,
                MeshCount = meshes.Count,
            };
            var frameAddress = Write(context, row);
            var pipeline = device.Indirect.GetCompute(drawShader);
            try
            {
                list.SetComputeRootSignature(device.Indirect.ComputeRoot);
                list.SetComputeRootConstantBufferView(IndirectCommands.FrameConstants, frameAddress);
                context.RequireState(entityDraws.Buffer, StateTracker.ShaderRead);
                context.RequireState(meshes.Buffer, StateTracker.ShaderRead);
                context.RequireState(drawCommands!, D12.ResourceStates.UnorderedAccess);
                context.States.Flush();
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource, drawAddress);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 1, entityDraws.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 2, meshes.Buffer.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered, drawCommands!.BufferCore.Address);
                list.SetPipelineState(pipeline);
                list.Dispatch((uint)(draws.Count + 63) / 64, 1, 1);
            }
            finally
            {
                context.EndExplicit();
            }
        }

        internal static Vector4 GetPlane(Frustum view, int index)
        {
            return new Vector4(view.Planes[index].Normal, view.Planes[index].D);
        }

        private static ulong Write<T>(DeviceContext context, in T row, int size = 0) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in row));
            bytes.CopyTo(context.AllocateConstants(Math.Max(size, bytes.Length), out var address));
            return address;
        }

        // ---- passes ----

        /// <summary>
        /// Runs the commands of a run of draws, with the targets and the blend, raster and depth states that are bound.
        /// Until <see cref="EndPass"/> nothing else can be drawn.
        /// </summary>
        /// <param name="camera">Of the scene, which may be moved by less than a pixel.</param>
        public void Draw(DeviceContext context, ShaderBatch batch, in DrawRun run, Camera camera, bool deferred)
        {
            if (!passOpen || passMaterial != run.Shape.Material)
            {
                EndPass(context);
                BeginPass(context, run.Shape.Material, camera);
            }
            var pipeline = context.GetMaterialPipeline(run.Shape.VertexShader, run.Shape.GetPixelShader(deferred), vertices);
            if (pipeline != passPipeline)
            {
                passList!.SetPipelineState(pipeline);
                passPipeline = pipeline;
            }
            if (World is { IsPicking: true })
            {
                World.Draw(passList!, run);
                return;
            }
            passList!.ExecuteIndirect(device.Indirect.MaterialDraws, (uint)run.Count, drawCommands!.BufferCore.Native!, (ulong)(batch.FirstCommand + run.First) * IndirectCommands.MaterialDrawStride, null, 0);
        }

        private void BeginPass(DeviceContext context, GpuMaterial material, Camera camera)
        {
            passList = context.BeginExplicit();
            passOpen = true;
            passMaterial = material;
            passPipeline = null;

            // may replace the heaps, so before anything is bound
            var shadowmap = shaders.Shadowmap;
            var shadowTexture = GetShadowTexture(context, shadowmap?.DepthView);
            var sampler = material switch
            {
                GpuMaterial.Terrain => shaders.Terrain.PixelSampler,
                GpuMaterial.Trees => shaders.Trees.PixelSampler,
                GpuMaterial.TreesLod => shaders.TreesLod.PixelSampler,
                _ => shaders.Basic.PixelSampler,
            };
            var depthSampler = shadowmap?.DepthSampler
                ?? (comparison ??= DXUtility.CreateSamplerState(device, TextureAddressMode.Border, default, Comparison.Less, Filter.ComparisonMinMagLinearMipPoint, 0, 0.0f, 0.0f, 0.0f));
            var samplers = context.GetSamplerTable(sampler, depthSampler);
            var textureTable = context.TextureTable;

            if (constantsFence != device.CurrentFence)
            {
                constantsFence = device.CurrentFence;
                Array.Clear(lightAddresses);
                // The shaders read the cascades by number, and WARP further than that: see WriteFrame.
                shadowAddress = shadowmap is { VarsAddress: not 0 } ? shadowmap.VarsAddress : Write(context, shadowmap == null ? default : shadowmap.GetFinalRenderVars(), MaximumConstants);
                passAddress = Write(context, new PassRow { CameraPosition = camera.Position, Timer = shaders.Trees.WindTimer, ShadowTexture = shadowTexture });
            }
            if (lightAddresses[(int)material] == 0)
            {
                lightAddresses[(int)material] = WriteLights(context, material, camera);
            }

            context.RequireState(entities.Buffer, StateTracker.ShaderRead);
            context.RequireState(constants.Buffer, D12.ResourceStates.VertexAndConstantBuffer);
            if (World is { IsPicking: true })
            {
                World.RequireCommands(context);
            }
            else
            {
                context.RequireState(drawCommands!, D12.ResourceStates.IndirectArgument);
            }
            if (shadowmap != null)
            {
                context.RequireShaderRead(shadowmap.DepthView);
            }
            context.SetAllTargets();
            passList.SetGraphicsRootSignature(device.Indirect.MaterialRoot);
            passList.SetGraphicsRootConstantBufferView(IndirectCommands.VertexScene, viewAddress);
            passList.SetGraphicsRootConstantBufferView(IndirectCommands.PixelScene, lightAddresses[(int)material]);
            passList.SetGraphicsRootConstantBufferView(IndirectCommands.ShadowConstants, shadowAddress);
            passList.SetGraphicsRootConstantBufferView(IndirectCommands.PassConstants, passAddress);
            passList.SetGraphicsRootShaderResourceView(IndirectCommands.EntityTable, entities.Buffer.BufferCore.Address);
            passList.SetGraphicsRootDescriptorTable(IndirectCommands.MaterialTextures, textureTable);
            passList.SetGraphicsRootDescriptorTable(IndirectCommands.MaterialSamplers, samplers);
            passList.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
        }

        /// <summary>The constants of the pixel shader that are the same for all it draws, and with them the vertex shader's.</summary>
        private ulong WriteLights(DeviceContext context, GpuMaterial material, Camera camera)
        {
            BasicShaderVSSceneVars view = default;
            BasicShaderPSSceneVars basic = default;
            shaders.Basic.GetSceneVars(camera, shaders.Shadowmap, shaders.GlobalLights, ref view, ref basic);
            viewAddress = Write(context, view);
            switch (material)
            {
                case GpuMaterial.Terrain:
                    TerrainShaderPSSceneVars terrain = default;
                    shaders.Terrain.GetSceneVars(shaders.Shadowmap, shaders.GlobalLights, ref terrain);
                    return Write(context, terrain);
                case GpuMaterial.Trees:
                    BasicShaderPSSceneVars trees = default;
                    shaders.Trees.GetSceneVars(shaders.Shadowmap, shaders.GlobalLights, ref trees);
                    return Write(context, trees);
                case GpuMaterial.TreesLod:
                    return Write(context, new TreesLodShaderPSSceneVars { GlobalLights = shaders.GlobalLights.Params });
                default:
                    return Write(context, basic);
            }
        }

        private uint GetShadowTexture(DeviceContext context, ShaderResourceView? view)
        {
            if (view != shadowView)
            {
                FreeShadowTexture();
                if (view != null)
                {
                    var slot = context.Textures.Allocate(view);
                    if (slot < 0)
                    {
                        throw new InvalidOperationException("There is no room for the texture of the shadow map.");
                    }
                    (shadowView, shadowSlot) = (view, slot);
                }
            }
            return (uint)shadowSlot;
        }

        private void FreeShadowTexture()
        {
            if (shadowView != null)
            {
                device.ImmediateContext.Textures.Free(shadowSlot);
                (shadowView, shadowSlot) = (null, TextureSlots.None);
            }
        }

        /// <summary>Has to be called before anything is drawn on the old path, or a target or state changes.</summary>
        public void EndPass(DeviceContext context)
        {
            if (passOpen)
            {
                passOpen = false;
                context.EndExplicit();
            }
        }
    }
}
