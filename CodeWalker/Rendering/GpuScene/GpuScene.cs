using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.Direct3D;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;
using Matrix = SharpDX.Matrix;
using Vector3 = SharpDX.Vector3;
using Vector4 = SharpDX.Vector4;

namespace CodeWalker.Rendering
{
    /// <summary>A model that the GPU scene knows. Belongs to the <see cref="Renderable"/> it was made for.</summary>
    internal sealed class GpuModel(GpuScene scene, Renderable renderable)
    {
        public readonly GpuScene Scene = scene;
        public readonly Renderable Renderable = renderable;
        public readonly Dictionary<YmapEntityDef, GpuInstance> Instances = [];

        /// <summary>By the position of the geometry in the high detail models. Null where the GPU does not draw it.</summary>
        public readonly List<GpuMesh?> Meshes = [];
        public int MeshCount;
        public int LastFrame = -1;
        public bool Released;
    }

    internal sealed class GpuMesh(RenderableGeometry geometry)
    {
        public readonly RenderableGeometry Geometry = geometry;
        public int Slot;
        public int InstanceCount;
        public MeshRow Row;
        public ShaderResourceView? Texture;

        // what decided that the geometry casts a shadow
        public uint ShaderFile;
        public byte Bucket;
    }

    /// <summary>An entity drawn with one model.</summary>
    internal sealed class GpuInstance(GpuModel model, YmapEntityDef entity)
    {
        public readonly GpuModel Model = model;
        public readonly YmapEntityDef Entity = entity;
        public int Slot = -1;

        /// <summary>First of a chain through GpuScene.nextItem, or -1.</summary>
        public int FirstItem = -1;

        /// <summary>Place in the list of all instances.</summary>
        public int Index;
        public int LastFrame = -1;

        // as submitted this frame
        public EntityRow Row;
        public Vector3 BBMin;
        public Vector3 BBMax;
        public float Distance;
    }

    /// <summary>
    /// The world as the GPU sees it: tables of entities, meshes and materials that change only when something is
    /// loaded, unloaded or edited. The renderer says each frame which entities it picked; compute shaders find out what
    /// casts a shadow into which cascade and write the draw commands.
    /// Belongs to one world view. Only the thread that renders may use it.
    /// </summary>
    internal sealed class GpuScene : IDisposable
    {
        public const int MaximumCascades = 8;
        public const int MaximumGroups = 32;

        /// <summary>Frames after which an entity that is no longer picked is forgotten: unloaded, deleted or far away.</summary>
        internal const int IdleFrames = 600;
        private const int CheckedPerFrame = 256;

        private const int MaximumEntities = 1 << 20;
        private const int MaximumItems = 1 << 22; // 65535 groups of 64 are the most that one dispatch can do
        private const int MaximumMeshes = 1 << 18;
        private const int MaximumConstants = 4096 * 16;
        private const int GroupCounters = MaximumCascades * MaximumGroups;
        private const uint EmptyRow = ItemRow.None;

        private static readonly Dictionary<VertexType, int> groups = GetGroups();

        private readonly Device device;
        private readonly SceneTable<EntityRow> entities;
        private readonly SceneTable<ItemRow> items;
        private readonly SceneTable<MeshRow> meshes;
        private readonly SceneTable<MaterialRow> materials;
        private readonly RangeAllocator instanceRanges = new();
        private readonly Dictionary<ShaderResourceView, (int Slot, int Users)> textures = [];
        private readonly HashSet<GpuModel> models = [];
        private readonly List<GpuInstance> instances = [];
        private readonly List<GpuModel> frameModels = [];
        private readonly List<GpuInstance> frameInstances = [];
        private readonly int[] groupMeshes = new int[MaximumGroups];
        private readonly ReadbackRing results;

        private readonly IndirectShader cullShader = Load(ShaderKind.Compute, "GpuShadowCullCS");
        private readonly IndirectShader commandShader = Load(ShaderKind.Compute, "GpuShadowCommandsCS");
        private readonly IndirectShader vertexShader = Load(ShaderKind.Vertex, "GpuShadowVS");
        private readonly IndirectShader pixelShader = Load(ShaderKind.Pixel, "GpuShadowPS");
        private readonly D12.ID3D12PipelineState?[] pipelines = new D12.ID3D12PipelineState?[MaximumGroups];

        private int[] nextItem;
        private uint[] picked = new uint[64];
        private int frame;
        private int nextCheck;
        private bool disposed;

        private Buffer? counts;
        private Buffer? visible;
        private Buffer? commands;
        private Buffer? groupCounts;

        /// <summary>Models that only show in reflections are drawn as well.</summary>
        public bool RenderProxies { get; set; }

        /// <summary>What the casters picked this frame cover together. Nothing if the minimum is above the maximum.</summary>
        public Vector3 CasterMin { get; private set; }
        public Vector3 CasterMax { get; private set; }

        /// <summary>Meshes drawn into all cascades, two or three frames ago.</summary>
        public int DrawnMeshes { get; private set; }

        public int ModelCount => models.Count;
        public int InstanceCount => instances.Count;
        public int TextureCount => textures.Count;
        internal SceneTable<EntityRow> Entities => entities;
        internal SceneTable<ItemRow> Items => items;
        internal SceneTable<MeshRow> Meshes => meshes;
        internal SceneTable<MaterialRow> Materials => materials;
        internal Buffer? VisibleInstances => visible;
        internal Buffer? GroupCounts => groupCounts;
        internal Buffer? Commands => commands;

        public long MemoryUse => entities.MemoryUse + items.MemoryUse + meshes.MemoryUse + materials.MemoryUse
            + SizeOf(counts) + SizeOf(visible) + SizeOf(commands) + SizeOf(groupCounts);

        /// <param name="capacity">Rows the tables start with. They grow when needed.</param>
        public GpuScene(Device device, int capacity = 4096)
        {
            if (IndirectCommands.GetProblem(device) is { } problem)
            {
                throw new NotSupportedException(problem);
            }
            this.device = device;
            entities = new SceneTable<EntityRow>(device, capacity, MaximumEntities);
            items = new SceneTable<ItemRow>(device, capacity * 2, MaximumItems);
            meshes = new SceneTable<MeshRow>(device, capacity, MaximumMeshes);
            materials = new SceneTable<MaterialRow>(device, capacity, MaximumMeshes, meshes.Slots);
            nextItem = new int[items.Capacity];
            results = new ReadbackRing(device, 2 * sizeof(uint));
        }

        private static IndirectShader Load(ShaderKind kind, string name)
        {
            return new IndirectShader(kind, PathUtil.ReadAllBytes("Shaders\\" + name + ".cso"));
        }

        private static long SizeOf(Buffer? buffer)
        {
            return buffer?.Description.SizeInBytes ?? 0;
        }

        private static Dictionary<VertexType, int> GetGroups()
        {
            var result = new Dictionary<VertexType, int>();
            foreach (var (type, _) in ShadowShader.StaticLayouts)
            {
                result.Add(type, result.Count);
            }
            return result;
        }

        // ---- what the renderer picked ----

        public void BeginFrame()
        {
            frame++;
            frameModels.Clear();
            frameInstances.Clear();
            ForgetIdle();
        }

        /// <summary>
        /// Adds an entity to the frame. What of it the GPU draws is known after <see cref="Prepare"/>: the geometries
        /// with <see cref="RenderableGeometry.OnGpu"/> set.
        /// </summary>
        /// <returns>False if the entity was added already, and has to be drawn in another way this time.</returns>
        public bool Submit(YmapEntityDef entity, in RenderableInst inst)
        {
            var renderable = inst.Renderable;
            var model = renderable.GpuModel;
            if (model == null || model.Scene != this)
            {
                model = new GpuModel(this, renderable);
                renderable.GpuModel = model;
                models.Add(model);
            }
            if (!model.Instances.TryGetValue(entity, out var instance))
            {
                instance = new GpuInstance(model, entity) { Index = instances.Count };
                model.Instances.Add(entity, instance);
                instances.Add(instance);
            }
            if (instance.LastFrame == frame)
            {
                return false;
            }
            instance.LastFrame = frame;
            instance.Row.Position = inst.Position;
            instance.Row.Radius = inst.Radius;
            instance.Row.Orientation = inst.Orientation;
            instance.Row.Scale = inst.Scale;
            instance.Row.SphereCentre = inst.BSCenter;
            instance.BBMin = inst.BBMin;
            instance.BBMax = inst.BBMax;
            instance.Distance = inst.Distance;
            frameInstances.Add(instance);
            if (model.LastFrame != frame)
            {
                model.LastFrame = frame;
                frameModels.Add(model);
            }
            return true;
        }

        /// <summary>
        /// Compares the tables with what was submitted. Looking at each model once per frame, just before it is drawn,
        /// catches every change: textures that arrived or left, edited materials, moved entities.
        /// </summary>
        public void Prepare(float maximumDistance)
        {
            Span<uint> result = stackalloc uint[2];
            if (results.TryRead(MemoryMarshal.AsBytes(result)))
            {
                DrawnMeshes = (int)result[0];
                if (result[1] != 0)
                {
                    throw new InvalidOperationException($"{result[1]} shadow casters had no room in the lists of the GPU.");
                }
            }

            foreach (var model in frameModels)
            {
                Update(model);
            }
            var words = entities.Count + frameInstances.Count + 31 >> 5;
            if (picked.Length < words)
            {
                picked = new uint[Math.Max(words, picked.Length * 2)];
            }
            Array.Clear(picked);
            CasterMin = new Vector3(float.MaxValue);
            CasterMax = new Vector3(float.MinValue);
            foreach (var instance in frameInstances)
            {
                if (instance.Model.MeshCount == 0 || !instance.Model.Renderable.GpuEligible)
                {
                    continue;
                }
                Update(instance);
                if (instance.Distance - instance.Row.Radius <= maximumDistance)
                {
                    picked[instance.Slot >> 5] |= 1u << (instance.Slot & 31);
                    CasterMin = Vector3.Min(CasterMin, instance.BBMin);
                    CasterMax = Vector3.Max(CasterMax, instance.BBMax);
                }
            }
        }

        private void Update(GpuInstance instance)
        {
            if (instance.Slot >= 0)
            {
                entities.Set(instance.Slot, instance.Row);
                return;
            }
            instance.Slot = entities.Add(instance.Row);
            foreach (var mesh in instance.Model.Meshes)
            {
                if (mesh != null)
                {
                    AddItem(instance, mesh);
                }
            }
        }

        private void Update(GpuModel model)
        {
            var renderable = model.Renderable;
            var eligible = renderable.GpuEligible;
            var index = 0;
            foreach (var part in renderable.HDModels)
            {
                var drawn = eligible && (RenderProxies || (part.Mask & 1) != 0);
                foreach (var geometry in part.Geometries)
                {
                    if (index == model.Meshes.Count)
                    {
                        model.Meshes.Add(null);
                    }
                    var mesh = model.Meshes[index];
                    if (mesh != null && mesh.Geometry != geometry)
                    {
                        Remove(model, index);
                        mesh = null;
                    }
                    geometry.OnGpu = drawn && !geometry.disableRendering && Update(model, index, mesh, part, geometry);
                    // The meshes of a model that is animated just now stay, but none of its entities are picked.
                    if (eligible && !geometry.OnGpu)
                    {
                        Remove(model, index);
                    }
                    index++;
                }
            }
            for (; index < model.Meshes.Count; index++)
            {
                Remove(model, index);
            }
        }

        /// <returns>False if the geometry casts no shadow, or needs something that the GPU path does not do.</returns>
        private bool Update(GpuModel model, int index, GpuMesh? mesh, RenderableModel part, RenderableGeometry geometry)
        {
            var vertices = geometry.VertexBuffer;
            var indices = geometry.IndexBuffer;
            if (geometry.DrawableGeom == null || vertices == null || indices == null || geometry.isHair || geometry.IndexCount <= 0
                || geometry.Topology != PrimitiveTopology.TriangleList || !groups.TryGetValue(geometry.VertexType, out var group))
            {
                return false;
            }
            var shader = geometry.DrawableGeom.Shader;
            var shaderFile = shader?.FileName.Hash ?? 0;
            var bucket = shader?.RenderBucket ?? 0;
            var added = mesh == null;
            if (added || mesh!.ShaderFile != shaderFile || mesh.Bucket != bucket)
            {
                if (!ShaderRenderBucket.CastsShadow(shaderFile, bucket))
                {
                    return false;
                }
                mesh ??= new GpuMesh(geometry);
                mesh.ShaderFile = shaderFile;
                mesh.Bucket = bucket;
            }

            var texture = ShadowShader.GetTexture(geometry);
            var view = texture?.ShaderResourceView;
            if (view != mesh.Texture)
            {
                if (view != null && !AddTexture(view))
                {
                    return false;
                }
                RemoveTexture(mesh.Texture);
                mesh.Texture = view;
            }
            var vars = ShadowShader.GetGeomVars(geometry, texture);
            var material = new MaterialRow
            {
                Texture = view == null ? 0 : (uint)textures[view].Slot,
                EnableTexture = vars.EnableTexture,
                EnableTint = vars.EnableTint,
                EnableWind = vars.EnableWind,
                WindOverrideParams = vars.WindOverrideParams,
                AlphaParams = vars.AlphaParams,
            };
            ref var row = ref mesh.Row;
            row.VertexAddress = vertices.BufferCore.Address;
            row.VertexSize = (uint)vertices.BufferCore.Size;
            row.VertexStride = (uint)geometry.VertexStride;
            row.IndexAddress = indices.BufferCore.Address;
            row.IndexSize = (uint)indices.BufferCore.Size;
            row.IndexCount = (uint)geometry.IndexCount;
            row.HasTransform = part.UseTransform ? 1u : 0;
            if (part.UseTransform)
            {
                ref var transform = ref part.Transform;
                row.Column1 = new Vector4(transform.M11, transform.M21, transform.M31, transform.M41);
                row.Column2 = new Vector4(transform.M12, transform.M22, transform.M32, transform.M42);
                row.Column3 = new Vector4(transform.M13, transform.M23, transform.M33, transform.M43);
            }
            if (added)
            {
                row.Group = (uint)group;
                mesh.Slot = meshes.Add(row);
                materials.Place(mesh.Slot, material);
                groupMeshes[group]++;
                model.Meshes[index] = mesh;
                model.MeshCount++;
                foreach (var instance in model.Instances.Values)
                {
                    if (instance.Slot >= 0)
                    {
                        AddItem(instance, mesh);
                    }
                }
            }
            else
            {
                if (row.Group != group)
                {
                    groupMeshes[row.Group]--;
                    groupMeshes[group]++;
                    row.Group = (uint)group;
                }
                meshes.Set(mesh.Slot, row);
                materials.Set(mesh.Slot, material);
            }
            return true;
        }

        private void AddItem(GpuInstance instance, GpuMesh mesh)
        {
            var item = items.Add(new ItemRow { Entity = (uint)instance.Slot, Mesh = (uint)mesh.Slot });
            if (nextItem.Length < items.Capacity)
            {
                Array.Resize(ref nextItem, items.Capacity);
            }
            nextItem[item] = instance.FirstItem;
            instance.FirstItem = item;
            if (++mesh.InstanceCount > mesh.Row.Capacity)
            {
                if (mesh.Row.Capacity > 0)
                {
                    instanceRanges.Free((int)mesh.Row.FirstInstance, (int)mesh.Row.Capacity);
                }
                mesh.Row.Capacity = BitOperations.RoundUpToPowerOf2((uint)Math.Max(4, mesh.InstanceCount));
                mesh.Row.FirstInstance = (uint)instanceRanges.Allocate((int)mesh.Row.Capacity);
                meshes.Set(mesh.Slot, mesh.Row);
            }
        }

        private bool AddTexture(ShaderResourceView view)
        {
            if (textures.TryGetValue(view, out var known))
            {
                textures[view] = (known.Slot, known.Users + 1);
                return true;
            }
            if (view.ViewCore.Dimension != (int)ShaderResourceViewDimension.Texture2D)
            {
                return false;
            }
            var slot = device.ImmediateContext.Textures.Allocate(view);
            if (slot < 0)
            {
                return false;
            }
            textures.Add(view, (slot, 1));
            return true;
        }

        private void RemoveTexture(ShaderResourceView? view)
        {
            if (view == null)
            {
                return;
            }
            var (slot, users) = textures[view];
            if (users > 1)
            {
                textures[view] = (slot, users - 1);
                return;
            }
            textures.Remove(view);
            device.ImmediateContext.Textures.Free(slot);
        }

        // ---- what goes away ----

        /// <summary>Has to be called before the buffers of a model are freed.</summary>
        public void Release(GpuModel model)
        {
            if (disposed || model.Released)
            {
                return;
            }
            model.Released = true;
            foreach (var instance in model.Instances.Values)
            {
                RemoveRows(instance);
                RemoveFromList(instance);
            }
            model.Instances.Clear();
            for (var i = 0; i < model.Meshes.Count; i++)
            {
                Remove(model, i);
            }
            models.Remove(model);
            if (model.Renderable.GpuModel == model)
            {
                model.Renderable.GpuModel = null;
            }
        }

        private void Remove(GpuModel model, int index)
        {
            if (model.Meshes[index] is not { } mesh)
            {
                return;
            }
            model.Meshes[index] = null;
            model.MeshCount--;
            if (mesh.InstanceCount > 0)
            {
                foreach (var instance in model.Instances.Values)
                {
                    RemoveItem(instance, mesh);
                }
            }
            if (mesh.Row.Capacity > 0)
            {
                instanceRanges.Free((int)mesh.Row.FirstInstance, (int)mesh.Row.Capacity);
            }
            RemoveTexture(mesh.Texture);
            groupMeshes[mesh.Row.Group]--;
            materials.Set(mesh.Slot, default);
            meshes.Remove(mesh.Slot, default);
        }

        private void RemoveItem(GpuInstance instance, GpuMesh mesh)
        {
            var previous = -1;
            for (var item = instance.FirstItem; item >= 0; previous = item, item = nextItem[item])
            {
                if (items.Rows[item].Mesh != mesh.Slot)
                {
                    continue;
                }
                if (previous < 0)
                {
                    instance.FirstItem = nextItem[item];
                }
                else
                {
                    nextItem[previous] = nextItem[item];
                }
                items.Remove(item, new ItemRow { Entity = EmptyRow, Mesh = EmptyRow });
                mesh.InstanceCount--;
                return;
            }
        }

        private void RemoveRows(GpuInstance instance)
        {
            if (instance.Slot < 0)
            {
                return;
            }
            foreach (var mesh in instance.Model.Meshes)
            {
                if (mesh != null)
                {
                    RemoveItem(instance, mesh);
                }
            }
            entities.Remove(instance.Slot, default);
            instance.Slot = -1;
        }

        private void RemoveFromList(GpuInstance instance)
        {
            var last = instances[^1];
            instances[instance.Index] = last;
            last.Index = instance.Index;
            instances.RemoveAt(instances.Count - 1);
        }

        // Nobody says when a ymap is unloaded or an entity deleted, only that it is not picked any more.
        private void ForgetIdle()
        {
            for (var i = Math.Min(CheckedPerFrame, instances.Count); i > 0; i--)
            {
                if (nextCheck >= instances.Count)
                {
                    nextCheck = 0;
                }
                if (instances.Count == 0)
                {
                    return;
                }
                var instance = instances[nextCheck];
                if (frame - instance.LastFrame <= IdleFrames)
                {
                    nextCheck++;
                    continue;
                }
                var model = instance.Model;
                RemoveRows(instance);
                RemoveFromList(instance);
                model.Instances.Remove(instance.Entity);
                if (model.Instances.Count == 0)
                {
                    Release(model);
                }
            }
        }

        // ---- drawing ----

        /// <summary>
        /// Draws the casters picked in <see cref="Prepare"/> into the cascades. The depth buffer and the raster and depth
        /// states of the shadow map have to be bound.
        /// </summary>
        public void DrawShadows(DeviceContext context, Shadowmap shadowmap, Vector4 wind)
        {
            if (meshes.Used == 0 || items.Used == 0)
            {
                DrawnMeshes = 0;
                return;
            }
            var list = context.BeginExplicit(); // first, because it may submit, and constants last for one submission
            var cascades = shadowmap.CascadeCount;
            entities.Upload(context);
            items.Upload(context);
            meshes.Upload(context);
            materials.Upload(context);
            var visibleStride = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(1024, instanceRanges.HighWater));
            Ensure(ref counts, meshes.Capacity * cascades, sizeof(uint));
            Ensure(ref visible, visibleStride * cascades, sizeof(uint));
            Ensure(ref commands, meshes.Capacity * cascades, IndirectCommands.DrawStride);
            Ensure(ref groupCounts, GroupCounters + 2, sizeof(uint));
            context.UpdateRanges(groupCounts!, stackalloc byte[(GroupCounters + 2) * sizeof(uint)], [(0, (GroupCounters + 2) * sizeof(uint))]);

            var constants = WriteFrame(context, shadowmap, wind, visibleStride);
            var bits = MemoryMarshal.AsBytes(picked.AsSpan());
            bits.CopyTo(context.AllocateConstants(bits.Length, out var pickedAddress));

            var indirect = device.Indirect;
            var cull = indirect.GetCompute(cullShader);
            var build = indirect.GetCompute(commandShader);
            for (var group = 0; group < groups.Count; group++)
            {
                if (groupMeshes[group] > 0)
                {
                    pipelines[group] ??= CreatePipeline(context, group);
                }
            }

            var textureTable = context.TextureTable;
            try
            {
                // which instances are visible
                list.SetComputeRootSignature(indirect.Root);
                list.SetComputeRootConstantBufferView(IndirectCommands.FrameConstants, constants);
                RequireTables(context);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource, entities.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 1, items.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 2, meshes.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 4, pickedAddress);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered, counts!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 1, visible!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 2, commands!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 3, groupCounts!.BufferCore.Address);
                context.RequireState(counts, D12.ResourceStates.UnorderedAccess);
                context.RequireState(visible, D12.ResourceStates.UnorderedAccess);
                context.States.Flush();
                list.SetPipelineState(cull);
                list.Dispatch((uint)(items.Count + 63) / 64, 1, 1);

                // what to draw for them
                context.RequireState(counts, D12.ResourceStates.UnorderedAccess);
                context.RequireState(commands, D12.ResourceStates.UnorderedAccess);
                context.RequireState(groupCounts, D12.ResourceStates.UnorderedAccess);
                context.States.Flush();
                list.SetPipelineState(build);
                list.Dispatch((uint)(meshes.Count + 63) / 64, 1, 1);

                context.RequireState(visible, StateTracker.ShaderRead);
                context.RequireState(commands, D12.ResourceStates.IndirectArgument);
                context.RequireState(groupCounts, D12.ResourceStates.IndirectArgument);
                context.SetDepthTarget();
                list.SetGraphicsRootSignature(indirect.Root);
                list.SetGraphicsRootConstantBufferView(IndirectCommands.FrameConstants, constants);
                list.SetGraphicsRootShaderResourceView(IndirectCommands.FirstResource, entities.Buffer.BufferCore.Address);
                list.SetGraphicsRootShaderResourceView(IndirectCommands.FirstResource + 2, meshes.Buffer.BufferCore.Address);
                list.SetGraphicsRootShaderResourceView(IndirectCommands.FirstResource + 3, materials.Buffer.BufferCore.Address);
                list.SetGraphicsRootShaderResourceView(IndirectCommands.FirstResource + 5, visible.BufferCore.Address);
                list.SetGraphicsRootDescriptorTable(IndirectCommands.TextureTable, textureTable);
                list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
                var first = 0;
                for (var group = 0; group < groups.Count; group++)
                {
                    var count = groupMeshes[group];
                    if (count == 0)
                    {
                        continue;
                    }
                    list.SetPipelineState(pipelines[group]!);
                    for (var cascade = 0; cascade < cascades; cascade++)
                    {
                        var viewport = shadowmap.Cascades[cascade].DepthRenderVP;
                        list.RSSetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height, viewport.MinDepth, viewport.MaxDepth);
                        list.SetGraphicsRoot32BitConstant(IndirectCommands.PassConstant, (uint)cascade, 0);
                        list.ExecuteIndirect(indirect.Draws, (uint)count, commands.BufferCore.Native!, (ulong)(cascade * meshes.Capacity + first) * IndirectCommands.DrawStride,
                            groupCounts.BufferCore.Native!, (ulong)(cascade * MaximumGroups + group) * sizeof(uint));
                    }
                    first += count;
                }
            }
            finally
            {
                context.EndExplicit();
            }
            results.Copy(groupCounts, GroupCounters * sizeof(uint));
        }

        private void RequireTables(DeviceContext context)
        {
            context.RequireState(entities.Buffer, StateTracker.ShaderRead);
            context.RequireState(items.Buffer, StateTracker.ShaderRead);
            context.RequireState(meshes.Buffer, StateTracker.ShaderRead);
            context.RequireState(materials.Buffer, StateTracker.ShaderRead);
        }

        private D12.ID3D12PipelineState CreatePipeline(DeviceContext context, int group)
        {
            var (type, fields) = ShadowShader.StaticLayouts[group];
            var depth = context.OutputMerger.Depth ?? throw new InvalidOperationException("The shadow map is not bound.");
            return device.Indirect.GetDepthOnly(vertexShader, pixelShader, InputLayoutCore.Get(device, VertexTypeGTAV.GetLayout(type, fields)),
                context.Rasterizer.Current!, context.OutputMerger.DepthStencil!, depth);
        }

        private ulong WriteFrame(DeviceContext context, Shadowmap shadowmap, Vector4 wind, int visibleStride)
        {
            var row = new FrameRow
            {
                SceneOrigin = shadowmap.SceneOrigin,
                EntityCount = entities.Count,
                ItemCount = items.Count,
                MeshCount = meshes.Count,
                CascadeCount = shadowmap.CascadeCount,
                MeshStride = meshes.Capacity,
                VisibleStride = visibleStride,
                WindVector = wind,
            };
            for (var i = 0; i < shadowmap.CascadeCount; i++)
            {
                var cascade = shadowmap.Cascades[i];
                row.Cascades[i] = new CascadeRow
                {
                    ViewProj = Matrix.Transpose(cascade.Matrix),
                    MinRadius = cascade.WorldUnitsPerTexel * 5.0f,
                    WorldToCascade = cascade.WorldUnitsToCascadeUnits * 2.0f,
                };
            }
            var first = 0;
            for (var group = 0; group < groups.Count; group++)
            {
                row.Groups[group] = new SharpDX.Int4(first, groupMeshes[group], 0, 0);
                first += groupMeshes[group];
            }
            var bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<FrameRow>(in row));
            // The shaders index the cascades and groups. For threads that have ended already, WARP still reads with whatever
            // is left in the index, anywhere in the most a constant buffer can hold, and loses the device where no memory is.
            bytes.CopyTo(context.AllocateConstants(MaximumConstants, out var address));
            return address;
        }

        private void Ensure(ref Buffer? buffer, int count, int stride)
        {
            var size = checked(count * stride);
            if (buffer?.Description.SizeInBytes == size)
            {
                return;
            }
            buffer?.Dispose();
            buffer = null;
            buffer = new Buffer(device, size, ResourceUsage.Default, BindFlags.UnorderedAccess | BindFlags.ShaderResource, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, stride);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            foreach (var model in models)
            {
                if (model.Renderable.GpuModel == model)
                {
                    model.Renderable.GpuModel = null;
                }
            }
            foreach (var (slot, _) in textures.Values)
            {
                device.ImmediateContext.Textures.Free(slot);
            }
            textures.Clear();
            entities.Dispose();
            items.Dispose();
            meshes.Dispose();
            materials.Dispose();
            counts?.Dispose();
            visible?.Dispose();
            commands?.Dispose();
            groupCounts?.Dispose();
            results.Dispose();
        }
    }
}
