using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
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
        /// <summary>In the same places what the GPU can draw in no pass, so that this is not found out each frame.</summary>
        public readonly List<GpuMesh?> Refused = [];
        public int MeshCount;
        /// <summary>Meshes that cast a shadow.</summary>
        public int CasterCount;
        public int LastFrame = -1;
        public bool Released;

        // where the GPU picks what is drawn
        /// <summary>Those that look like this.</summary>
        public readonly List<ArchetypeNode> Archetypes = [];
        /// <summary>The meshes that the GPU draws for each entity.</summary>
        public readonly List<GpuMesh> Parts = [];
        /// <summary>There is something that the CPU has to draw.</summary>
        public bool HasLeftovers;
        /// <summary>Place of the parts in their table, with room for some more.</summary>
        public int FirstPart;
        public int PartCapacity;
        /// <summary>Entities that may be drawn with it.</summary>
        public int Users;
        private int reported;

        /// <summary>Has to be called when something about the model or its textures has changed. May be called by any thread.</summary>
        public void Report()
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
            {
                Scene.Report(this);
            }
        }

        /// <summary>From now on changes are reported again. Has to come before looking at the model.</summary>
        public void Heard()
        {
            Interlocked.Exchange(ref reported, 0);
        }
    }

    internal sealed class GpuMesh(GpuModel model, RenderableGeometry geometry)
    {
        public readonly GpuModel Model = model;
        public readonly RenderableGeometry Geometry = geometry;
        public int Slot = -1;

        // What decides how the geometry is drawn. If one of them changes, it is another mesh.
        public readonly VertexType Type = geometry.VertexType;
        public readonly uint ShaderFile = geometry.DrawableGeom?.Shader?.FileName.Hash ?? 0;
        public readonly uint ShaderName = geometry.DrawableGeom?.Shader?.Name.Hash ?? 0;
        public readonly byte Bucket = geometry.DrawableGeom?.Shader?.RenderBucket ?? 0;

        // in shadows
        public bool CastsShadow;
        public int InstanceCount;
        public MeshRow Row;
        public ShaderResourceView? Texture;

        // in the world view
        /// <summary>Null if the old path draws the geometry there.</summary>
        public GpuShape? Shape;
        public VertexSlots Vertices;
        public bool IsDecal;
        public ShaderFamily Family;
        public GeometryTextures Textures;
        public MaterialConstants Constants;
        public BoundsRow Bounds;
        /// <summary>The batch that the geometry was last added to, or belongs to as a part.</summary>
        public ShaderBatch? Batch;
        /// <summary>Among the parts of its model.</summary>
        public bool IsPart;
        public int LastFrame = -1;

        // what the rows were made from
        public int Changes = -1;
        public int Settings = -1;
        public Matrix Transform;
        public SeenTexture[] Seen = [];

        /// <summary>Whether it still is the geometry that was classified.</summary>
        public bool Is(RenderableGeometry geometry)
        {
            return Geometry == geometry && IsCurrent;
        }

        public bool IsCurrent
        {
            get
            {
                var shader = Geometry.DrawableGeom?.Shader;
                return Type == Geometry.VertexType && ShaderFile == (shader?.FileName.Hash ?? 0) && ShaderName == (shader?.Name.Hash ?? 0) && Bucket == (shader?.RenderBucket ?? 0);
            }
        }
    }

    /// <summary>
    /// All that the shader classes look at of a texture. It is loaded and unloaded by another thread, which does not know
    /// who uses it.
    /// </summary>
    internal readonly record struct SeenTexture(RenderableTexture? Texture, ShaderResourceView? View, bool IsLoaded, uint Name, int Height)
    {
        public static SeenTexture Get(RenderableTexture? texture)
        {
            if (texture == null)
            {
                return default;
            }
            var source = texture.Key;
            return new SeenTexture(texture, texture.ShaderResourceView, texture.IsLoaded, source.NameHash, source.Height);
        }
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
        public RenderableInst Inst;
        public EntityRow Row;
        public EntityDrawRow Draw;
        /// <summary>Whether the meshes of the model can be drawn by the GPU for this entity.</summary>
        public bool IsDrawn;
    }

    /// <summary>
    /// The world as the GPU sees it: tables of entities, meshes and materials that change only when something is
    /// loaded, unloaded or edited. The renderer says each frame which entities it picked; compute shaders find out what
    /// is in view and what casts a shadow into which cascade, and write the draw commands.
    /// Belongs to one world view. Only the thread that renders may use it.
    /// </summary>
    internal sealed partial class GpuScene : IDisposable
    {
        public const int MaximumCascades = 8;
        public const int MaximumGroups = 32;

        /// <summary>Frames after which an entity that is no longer picked is forgotten: unloaded, deleted or far away.</summary>
        internal const int IdleFrames = 600;
        private const int CheckedPerFrame = 256;

        internal const int MaximumEntities = 1 << 20;
        private const int MaximumItems = 1 << 22; // 65535 groups of 64 are the most that one dispatch can do
        private const int MaximumMeshes = 1 << 18;
        internal const int MaximumConstants = 4096 * 16;
        private const int GroupCounters = MaximumCascades * MaximumGroups;
        private const uint EmptyRow = ItemRow.None;

        private static readonly Dictionary<VertexType, int> groups = GetGroups();

        private readonly Device device;
        private readonly SceneTable<EntityRow> entities;
        private readonly SceneTable<ItemRow> items;
        private readonly SceneTable<MeshRow> meshes;
        private readonly SceneTable<MaterialRow> materials;
        private readonly SceneTable<EntityDrawRow> entityDraws;
        private readonly SceneTable<MaterialConstants> constants;
        private readonly SceneTable<BoundsRow> bounds;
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
        private int settings;
        private (WorldRenderMode, ShaderParamNames, bool, float, WorldRenderMode, ShaderParamNames) knownSettings;

        private Buffer? counts;
        private Buffer? visible;
        private Buffer? commands;
        private Buffer? groupCounts;

        /// <summary>Lets the GPU pick what is drawn, or null as long as nobody has asked for that.</summary>
        public GpuWorld? World { get; private set; }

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
        internal SceneTable<EntityDrawRow> EntityDraws => entityDraws;
        internal SceneTable<MaterialConstants> MaterialConstants => constants;
        internal SceneTable<BoundsRow> MeshBounds => bounds;
        internal InputLayoutCore VertexLayout => vertices;
        /// <summary>Meshes of terrain that something may shine through.</summary>
        internal int TranslucentTerrain { get; private set; }
        internal Buffer? VisibleInstances => visible;
        internal Buffer? GroupCounts => groupCounts;
        internal Buffer? Commands => commands;

        public long MemoryUse => entities.MemoryUse + items.MemoryUse + meshes.MemoryUse + materials.MemoryUse + entityDraws.MemoryUse + constants.MemoryUse + bounds.MemoryUse
            + (World?.MemoryUse ?? 0) + Culler.MemoryUse + SizeOf(counts) + SizeOf(visible) + SizeOf(commands) + SizeOf(groupCounts) + SizeOf(drawCommands);

        /// <param name="shaders">Have the settings of the view, and turn materials into constants.</param>
        /// <param name="capacity">Rows the tables start with. They grow when needed.</param>
        public GpuScene(Device device, ShaderManager shaders, int capacity = 4096)
        {
            if (IndirectCommands.GetProblem(device) is { } problem)
            {
                throw new NotSupportedException(problem);
            }
            this.device = device;
            this.shaders = shaders;
            entities = new SceneTable<EntityRow>(device, capacity, MaximumEntities);
            items = new SceneTable<ItemRow>(device, capacity * 2, MaximumItems);
            meshes = new SceneTable<MeshRow>(device, capacity, MaximumMeshes);
            vertices = InputLayoutCore.Get(device, VertexSlots.Layout, IndirectCommands.VertexSlots);
            materials = new SceneTable<MaterialRow>(device, capacity, MaximumMeshes, meshes.Slots);
            entityDraws = new SceneTable<EntityDrawRow>(device, capacity, MaximumEntities, entities.Slots);
            constants = new SceneTable<MaterialConstants>(device, capacity, MaximumMeshes, meshes.Slots);
            bounds = new SceneTable<BoundsRow>(device, capacity, MaximumMeshes, meshes.Slots);
            nextItem = new int[items.Capacity];
            Culler = new GpuCuller(device);
            results = new ReadbackRing(device, 2 * sizeof(uint));
        }

        internal static IndirectShader Load(ShaderKind kind, string name)
        {
            return new IndirectShader(kind, PathUtil.ReadAllBytes("Shaders\\" + name + ".cso"));
        }

        /// <summary>Leaves out grass and lights that cannot be seen.</summary>
        public GpuCuller Culler { get; }

        public GpuWorld CreateWorld()
        {
            return World ??= new GpuWorld(device, this, shaders);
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
            if (World != null)
            {
                World.IsPicking = false;
                World.HasPyramid = false;
            }
            Culler.Clear();
            frameModels.Clear();
            frameInstances.Clear();
            ForgetReplaced();
            ForgetIdle();
        }

        /// <summary>Adds an entity to the frame, whose geometries can be given to <see cref="TryDraw"/> then.</summary>
        /// <param name="inView">The CPU has found it in the view of the camera. The GPU looks again then.</param>
        /// <returns>Null if the entity was added already, and has to be drawn in another way this time.</returns>
        public GpuInstance? Submit(YmapEntityDef entity, in RenderableInst inst, bool inView = false)
        {
            var renderable = inst.Renderable;
            var model = renderable.GpuModel;
            if (model == null || model.Scene != this)
            {
                model = GetModel(renderable); // so that it is drawn by the GPU from the start
            }
            if (!model.Instances.TryGetValue(entity, out var instance))
            {
                instance = new GpuInstance(model, entity) { Index = instances.Count };
                model.Instances.Add(entity, instance);
                instances.Add(instance);
            }
            if (instance.LastFrame == frame)
            {
                return null;
            }
            instance.LastFrame = frame;
            instance.Inst = inst;
            instance.Row.Position = inst.Position;
            instance.Row.Radius = inst.Radius;
            instance.Row.Orientation = inst.Orientation;
            instance.Row.Scale = inst.Scale;
            instance.Row.SphereCentre = inst.BSCenter;
            instance.Draw.Tint = inst.TintPaletteIndex | (inst.IsInterior ? EntityDrawRow.Interior : 0);
            instance.Draw.Ambient = inst.AmbientScale ?? SharpDX.Vector2.One;
            instance.Draw.Boxes = !inView ? 0u : !entity.HasLights ? 1u : 2u; // as in RenderLodManager.EntityInFrustum
            instance.Draw.BoxCentre = entity.BBCenter;
            instance.Draw.BoxExtent = entity.BBExtent;
            instance.Draw.LightsCentre = entity.LightsBBCenter;
            instance.Draw.LightsExtent = entity.LightsBBExtent;
            instance.IsDrawn = renderable.GpuEligible && inst.TintPaletteIndex < EntityDrawRow.Interior;
            if (model.MeshCount > 0 && renderable.GpuEligible)
            {
                Update(instance);
            }
            frameInstances.Add(instance);
            if (model.LastFrame != frame)
            {
                model.LastFrame = frame;
                frameModels.Add(model);
            }
            return instance;
        }

        /// <summary>The model of a renderable, which is known from then on.</summary>
        public GpuModel GetModel(Renderable renderable)
        {
            var model = renderable.GpuModel;
            if (model == null || model.Scene != this)
            {
                model = new GpuModel(this, renderable);
                renderable.GpuModel = model;
                models.Add(model);
                CheckSettings();
                Update(model);
            }
            return model;
        }

        private readonly ConcurrentQueue<GpuModel> reports = new();

        public void Report(GpuModel model)
        {
            reports.Enqueue(model);
        }

        /// <summary>Brings the models up to date that something was reported of, or all if the settings have changed.</summary>
        public void UpdateReported()
        {
            if (CheckSettings())
            {
                UpdateAll();
            }
            while (reports.TryDequeue(out var model))
            {
                model.Heard();
                if (!model.Released)
                {
                    Update(model);
                }
            }
        }

        public void UpdateAll()
        {
            foreach (var model in models)
            {
                model.Heard();
                Update(model);
            }
        }

        /// <summary>Told when a model was looked at.</summary>
        public Action<GpuModel>? Updated;
        /// <summary>Told before a model goes away.</summary>
        public Action<GpuModel>? Releasing;

        public IReadOnlyCollection<GpuModel> Models => models;

        /// <summary>
        /// Compares the tables with what was submitted. Looking at each model once per frame, just before it is drawn,
        /// catches every change: textures that arrived or left, edited materials, moved entities. The rows are only made
        /// again for what <see cref="HasChanged"/>. What of an entity casts
        /// its shadow with the help of the GPU is known then: the geometries with <see cref="RenderableGeometry.OnGpu"/> set.
        /// </summary>
        public void Prepare()
        {
            ReadResults();
            CheckSettings();
            foreach (var model in frameModels)
            {
                Update(model);
            }
            foreach (var instance in frameInstances)
            {
                if (instance.Slot < 0 && instance.Model.MeshCount > 0 && instance.Model.Renderable.GpuEligible)
                {
                    Update(instance);
                }
            }
            foreach (var mesh in replaced)
            {
                mesh.Batch!.TakeBack(this);
            }
        }

        /// <summary>Of the shadows. Has to be called once per frame.</summary>
        private void ReadResults()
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
        }

        /// <summary>Finds out what may cast a shadow. The GPU does the rest.</summary>
        public void PickCasters(float maximumDistance)
        {
            var words = entities.Count + 31 >> 5;
            if (picked.Length < words)
            {
                picked = new uint[Math.Max(words, picked.Length * 2)];
            }
            Array.Clear(picked);
            CasterMin = new Vector3(float.MaxValue);
            CasterMax = new Vector3(float.MinValue);
            foreach (var instance in frameInstances)
            {
                if (instance.Model.CasterCount > 0 && instance.Model.Renderable.GpuEligible && instance.Inst.Distance - instance.Row.Radius <= maximumDistance)
                {
                    picked[instance.Slot >> 5] |= 1u << (instance.Slot & 31);
                    CasterMin = Vector3.Min(CasterMin, instance.Inst.BBMin);
                    CasterMax = Vector3.Max(CasterMax, instance.Inst.BBMax);
                }
            }
        }

        private void Update(GpuInstance instance)
        {
            if (instance.Slot >= 0)
            {
                entities.Set(instance.Slot, instance.Row);
                entityDraws.Set(instance.Slot, instance.Draw);
                return;
            }
            instance.Slot = entities.Add(instance.Row);
            entityDraws.Place(instance.Slot, instance.Draw);
            SetOwner(ref entityOwners, instance.Slot, instance);
            foreach (var mesh in instance.Model.Meshes)
            {
                if (mesh is { CastsShadow: true })
                {
                    AddItem(instance, mesh);
                }
            }
        }

        // What GetGeomVars of the shader classes looks at but for the geometry.
        private bool CheckSettings()
        {
            var current = (shaders.Basic.RenderMode, shaders.Basic.RenderTextureSampler, shaders.Basic.SpecularEnable, shaders.Basic.AlphaScale, shaders.Terrain.RenderMode, shaders.Terrain.RenderTextureSampler);
            if (current != knownSettings)
            {
                knownSettings = current;
                settings++;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the rows of a mesh have to be made again. Remembers what they are made from then. This comes first, so
        /// that what another thread changes in the meantime is found in the next frame.
        /// </summary>
        private bool HasChanged(GpuMesh mesh, RenderableModel part)
        {
            var geometry = mesh.Geometry;
            var changed = false;
            var changes = geometry.Changes;
            if (mesh.Changes != changes || mesh.Settings != settings)
            {
                mesh.Changes = changes;
                mesh.Settings = settings;
                changed = true;
            }
            if (part.UseTransform != (mesh.Row.HasTransform != 0) || (part.UseTransform && part.Transform != mesh.Transform))
            {
                mesh.Transform = part.Transform;
                changed = true;
            }
            var textures = geometry.RenderableTextures;
            var texturesHD = geometry.RenderableTexturesHD;
            if (mesh.Seen.Length != textures.Length + texturesHD.Length)
            {
                ForgetSeen(mesh);
                mesh.Seen = new SeenTexture[textures.Length + texturesHD.Length];
                changed = true;
            }
            for (var i = 0; i < mesh.Seen.Length; i++)
            {
                var source = i < textures.Length ? textures[i] : texturesHD[i - textures.Length];
                if (source != mesh.Seen[i].Texture)
                {
                    source?.AddUser(mesh.Model); // before looking at it, as it may be loaded at any time
                    mesh.Seen[i].Texture?.RemoveUser(mesh.Model);
                    mesh.Seen[i] = new SeenTexture(source, null, false, 0, 0);
                    changed = true;
                }
                var texture = SeenTexture.Get(source);
                if (texture != mesh.Seen[i])
                {
                    mesh.Seen[i] = texture;
                    changed = true;
                }
            }
            // This shader class reads the parameters in the file itself.
            return changed || mesh.Shape is { Material: GpuMaterial.TreesLod };
        }

        private static void ForgetSeen(GpuMesh mesh)
        {
            foreach (var seen in mesh.Seen)
            {
                seen.Texture?.RemoveUser(mesh.Model);
            }
            mesh.Seen = [];
        }

        private void Update(GpuModel model)
        {
            Compare(model);
            Updated?.Invoke(model);
        }

        /// <summary>For tests: how often a model was compared with its rows.</summary>
        internal int Compared { get; private set; }

        private void Compare(GpuModel model)
        {
            Compared++;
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
                        model.Refused.Add(null);
                    }
                    if (model.Meshes[index] is { } mesh && !mesh.Is(geometry))
                    {
                        Remove(model, index);
                    }
                    var found = drawn && !geometry.disableRendering && Update(model, index, part, geometry);
                    geometry.OnGpu = found && model.Meshes[index]!.CastsShadow;
                    if (!found)
                    {
                        if (eligible)
                        {
                            Remove(model, index);
                        }
                        else if (model.Meshes[index] is { } resting && resting.LastFrame == frame)
                        {
                            // The meshes of a model that is animated just now stay, but none of its entities are drawn.
                            Replace(resting);
                        }
                    }
                    index++;
                }
            }
            for (; index < model.Meshes.Count; index++)
            {
                Remove(model, index);
            }
        }

        /// <returns>False if the geometry needs something that the GPU path does not do.</returns>
        private bool Update(GpuModel model, int index, RenderableModel part, RenderableGeometry geometry)
        {
            var mesh = model.Meshes[index];
            if (mesh != null && !HasChanged(mesh, part))
            {
                return true;
            }
            if (model.Refused[index] is { } refused)
            {
                if (refused.Is(geometry))
                {
                    return false;
                }
                model.Refused[index] = null;
            }
            var vertices = geometry.VertexBuffer;
            var indices = geometry.IndexBuffer;
            if (geometry.DrawableGeom == null || vertices == null || indices == null || geometry.isHair || geometry.IndexCount <= 0
                || geometry.Topology != PrimitiveTopology.TriangleList)
            {
                return false;
            }
            var added = mesh == null;
            if (mesh == null)
            {
                mesh = new GpuMesh(model, geometry);
                Classify(mesh);
                if (!mesh.CastsShadow && mesh.Shape == null)
                {
                    model.Refused[index] = mesh;
                    return false;
                }
                HasChanged(mesh, part);
            }

            MaterialRow material = default;
            if ((mesh.CastsShadow && !UpdateShadow(mesh, ref material)) || (mesh.Shape != null && !UpdateConstants(mesh, part)))
            {
                if (added)
                {
                    RemoveTextures(mesh);
                }
                return false;
            }
            ref var row = ref mesh.Row;
            row.VertexAddress = vertices.BufferCore.Address;
            row.VertexSize = (uint)vertices.BufferCore.Size;
            row.VertexStride = (uint)geometry.VertexStride;
            row.IndexAddress = indices.BufferCore.Address;
            row.IndexSize = (uint)indices.BufferCore.Size;
            row.IndexCount = (uint)geometry.IndexCount;
            row.Attributes = mesh.Vertices.Offsets;
            row.HasTransform = part.UseTransform ? 1u : 0;
            if (part.UseTransform)
            {
                ref var transform = ref part.Transform;
                row.Column1 = new Vector4(transform.M11, transform.M21, transform.M31, transform.M41);
                row.Column2 = new Vector4(transform.M12, transform.M22, transform.M32, transform.M42);
                row.Column3 = new Vector4(transform.M13, transform.M23, transform.M33, transform.M43);
            }
            if (!added)
            {
                meshes.Set(mesh.Slot, row);
                materials.Set(mesh.Slot, material);
                constants.Set(mesh.Slot, mesh.Constants);
                bounds.Set(mesh.Slot, UpdateBounds(mesh));
                return true;
            }

            row.Group = mesh.CastsShadow ? (uint)groups[mesh.Type] : EmptyRow;
            try
            {
                mesh.Slot = meshes.Add(row);
            }
            catch (InvalidOperationException)
            {
                RemoveTextures(mesh);
                throw;
            }
            materials.Place(mesh.Slot, material);
            constants.Place(mesh.Slot, mesh.Constants);
            bounds.Place(mesh.Slot, UpdateBounds(mesh));
            SetOwner(ref meshOwners, mesh.Slot, mesh);
            model.Meshes[index] = mesh;
            model.MeshCount++;
            geometry.GpuMesh = mesh;
            if (mesh.CastsShadow)
            {
                groupMeshes[mesh.Row.Group]++;
                model.CasterCount++;
                foreach (var instance in model.Instances.Values)
                {
                    if (instance.Slot >= 0)
                    {
                        AddItem(instance, mesh);
                    }
                }
            }
            return true;
        }

        /// <summary>Finds out which passes the GPU draws a geometry in.</summary>
        private static void Classify(GpuMesh mesh)
        {
            var family = ShaderRenderBucket.GetFamily(mesh.ShaderFile, mesh.Bucket, out var known);
            var casts = ShaderRenderBucket.CastsShadow(mesh.ShaderFile, mesh.Bucket);
            mesh.CastsShadow = casts && groups.ContainsKey(mesh.Type);
            if (known && mesh.CastsShadow == casts) // what is not among the draws of the old path cannot cast a shadow there
            {
                mesh.Shape = GpuShape.Get(family, mesh.Type);
                mesh.Vertices = mesh.Shape == null ? default : VertexSlots.Get(mesh.Type);
                mesh.Family = family;
                mesh.IsDecal = family is ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass;
            }
        }

        // Where the vertices can be, and whether anything behind them can be seen.
        private BoundsRow UpdateBounds(GpuMesh mesh)
        {
            BoundsRow row = default;
            var shape = mesh.Shape;
            var solid = IsSolid(mesh);
            if (mesh.Geometry.Bounds is { } box && shape != null && shape.Material != GpuMaterial.TreesLod) // which turn to the camera
            {
                row.Centre = (box.Min + box.Max) * 0.5f;
                row.Extent = (box.Max - box.Min) * 0.5f;
                row.Extent += (new Vector3(Math.Abs(row.Centre.X), Math.Abs(row.Centre.Y), Math.Abs(row.Centre.Z)) + row.Extent) * 1e-5f; // for the rounding
                var moves = false;
                if (shape.Material == GpuMaterial.Basic && mesh.Constants.BasicVertex.EnableWind != 0)
                {
                    moves = true;
                    var factors = mesh.Constants.BasicVertex.WindOverrideParams;
                    row.Wind = new Vector4(Math.Abs(factors.X), Math.Abs(factors.Y), 0, 0);
                }
                else if (shape.Material == GpuMaterial.Trees && mesh.Constants.TreeVertex.EnableWind != 0)
                {
                    moves = true;
                    // as in TreeVS.hlsli, where the weights of the four winds add up to 9 at most without their signs
                    var stiffness = 1 - Math.Clamp(0.3f * mesh.Constants.TreeGlobalParams.Z, 0, 1);
                    var wind = mesh.Constants.TreeWindParams.X > 0 ? mesh.Constants.TreeWindParams.X : 1;
                    var scale = 5 * Math.Max(Math.Abs(mesh.Constants.TreeGlobalParams.X), Math.Abs(mesh.Constants.TreeGlobalParams.Y));
                    row.Wind = new Vector4(0, 0, 9 * scale * wind * stiffness, 1.5f * stiffness);
                    var part = mesh.Row.HasTransform != 0 ? MathF.Sqrt(Square(mesh.Row.Column1) + Square(mesh.Row.Column2) + Square(mesh.Row.Column3)) : 1;
                    row.Flutter = 0.051f * box.Normal * part;
                }
                var numbers = (ReadOnlySpan<float>)[row.Centre.X, row.Centre.Y, row.Centre.Z, row.Extent.X, row.Extent.Y, row.Extent.Z, row.Flutter, row.Wind.X, row.Wind.Y, row.Wind.Z, row.Wind.W];
                foreach (var number in numbers)
                {
                    if (!float.IsFinite(number))
                    {
                        row = new BoundsRow { Flags = BoundsFlags.Unknown };
                        break;
                    }
                }
                // All in the first bucket is drawn before anything transparent. Its alpha does not count, but for terrain.
                if (!moves && mesh.Bucket == 0 && row.Flags == 0 && (mesh.Family == ShaderFamily.Terrain ? solid
                    : mesh.Family == ShaderFamily.Basic && mesh.Constants.Basic.AlphaMode == 3 && mesh.Constants.Basic.IsDecal == 0))
                {
                    row.Flags = BoundsFlags.Occluder;
                }
            }
            else
            {
                row.Flags = BoundsFlags.Unknown;
            }
            if (shape is { Material: GpuMaterial.Terrain })
            {
                row.Flags |= BoundsFlags.Terrain;
                if (mesh.Bucket == 0 && !solid)
                {
                    row.Flags |= BoundsFlags.Translucent;
                }
            }
            CountTranslucent(mesh.Bounds, -1);
            CountTranslucent(row, 1);
            mesh.Bounds = row;
            return row;

            static float Square(Vector4 column) => (column.X * column.X) + (column.Y * column.Y) + (column.Z * column.Z);
        }

        private void CountTranslucent(in BoundsRow row, int change)
        {
            if ((row.Flags & BoundsFlags.Translucent) != 0)
            {
                TranslucentTerrain += change;
            }
        }

        // The alpha of terrain comes from the textures of its four layers. One that is not there counts as solid.
        private static bool IsSolid(GpuMesh mesh)
        {
            for (var i = 2; i <= 5; i++)
            {
                if (mesh.Textures[i] is { } view && !Array.Exists(mesh.Seen, seen => seen.View == view && seen.Texture!.IsSolid))
                {
                    return false;
                }
            }
            return true;
        }

        private bool UpdateShadow(GpuMesh mesh, ref MaterialRow material)
        {
            var texture = ShadowShader.GetTexture(mesh.Geometry);
            var view = texture?.ShaderResourceView;
            if (!Replace(ref mesh.Texture, view))
            {
                return false;
            }
            var vars = ShadowShader.GetGeomVars(mesh.Geometry, texture);
            material.Texture = view == null ? 0 : (uint)textures[view].Slot;
            material.EnableTexture = vars.EnableTexture;
            material.EnableTint = vars.EnableTint;
            material.EnableWind = vars.EnableWind;
            material.WindOverrideParams = vars.WindOverrideParams;
            material.AlphaParams = vars.AlphaParams;
            return true;
        }

        private bool Replace(ref ShaderResourceView? current, ShaderResourceView? view)
        {
            if (view != current)
            {
                if (view != null && !AddTexture(view))
                {
                    return false;
                }
                RemoveTexture(current);
                current = view;
            }
            return true;
        }

        private void RemoveTextures(GpuMesh mesh)
        {
            ForgetSeen(mesh);
            Replace(ref mesh.Texture, null);
            for (var i = 0; i < GeometryTextures.Length; i++)
            {
                Replace(ref mesh.Textures[i], null);
            }
        }

        private static void SetOwner<T>(ref T?[] owners, int slot, T owner) where T : class
        {
            if (slot >= owners.Length)
            {
                Array.Resize(ref owners, Math.Max(slot + 1, owners.Length * 2));
            }
            owners[slot] = owner;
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
            mesh.InstanceCount++;
            Reserve(mesh, mesh.InstanceCount);
        }

        /// <summary>Makes room for the shadows of a number of entities.</summary>
        public void Reserve(GpuMesh mesh, int count)
        {
            if (count > mesh.Row.Capacity)
            {
                if (mesh.Row.Capacity > 0)
                {
                    instanceRanges.Free((int)mesh.Row.FirstInstance, (int)mesh.Row.Capacity);
                }
                mesh.Row.Capacity = BitOperations.RoundUpToPowerOf2((uint)Math.Max(4, count));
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
            Releasing?.Invoke(model);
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
            if (mesh.Geometry.GpuMesh == mesh)
            {
                mesh.Geometry.GpuMesh = null;
                mesh.Geometry.OnGpu = false;
            }
            if (mesh.LastFrame == frame && !model.Released)
            {
                Replace(mesh);
            }
            else
            {
                meshOwners[mesh.Slot] = null;
            }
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
            RemoveTextures(mesh);
            if (mesh.CastsShadow)
            {
                groupMeshes[mesh.Row.Group]--;
                model.CasterCount--;
            }
            materials.Set(mesh.Slot, default);
            constants.Set(mesh.Slot, default);
            CountTranslucent(mesh.Bounds, -1);
            bounds.Set(mesh.Slot, default);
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
            entityOwners[instance.Slot] = null;
            entityDraws.Set(instance.Slot, default);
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
                if (model.Instances.Count == 0 && model.Archetypes.Count == 0)
                {
                    Release(model);
                }
            }
        }

        // ---- drawing ----

        /// <summary>Brings the tables up to date that hold the world itself.</summary>
        public void UploadWorld(DeviceContext context)
        {
            entities.Upload(context);
            entityDraws.Upload(context);
            meshes.Upload(context);
            constants.Upload(context);
            bounds.Upload(context);
        }

        /// <summary>
        /// Draws the casters picked in <see cref="Prepare"/> into the cascades, or those that the GPU has picked. The depth
        /// buffer and the raster and depth states of the shadow map have to be bound.
        /// </summary>
        public void DrawShadows(DeviceContext context, Shadowmap shadowmap, Vector4 wind)
        {
            var picking = World is { IsPicking: true } ? World : null;
            if (meshes.Used == 0 || (picking == null && items.Used == 0))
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

            var constants = WriteFrame(context, shadowmap, wind, visibleStride, picking != null);
            ulong pickedAddress = 0;
            if (picking == null)
            {
                var bits = MemoryMarshal.AsBytes(picked.AsSpan());
                bits.CopyTo(context.AllocateConstants(bits.Length, out pickedAddress));
            }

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
                picking?.CullShadows(context, list, shadowmap, counts!, visible!);
                list.SetComputeRootSignature(indirect.ComputeRoot);
                list.SetComputeRootConstantBufferView(IndirectCommands.FrameConstants, constants);
                RequireTables(context);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource, entities.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 1, items.Buffer.BufferCore.Address);
                list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 2, meshes.Buffer.BufferCore.Address);
                if (picking == null)
                {
                    list.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + 4, pickedAddress);
                }
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered, counts!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 1, visible!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 2, commands!.BufferCore.Address);
                list.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + 3, groupCounts!.BufferCore.Address);
                if (picking == null)
                {
                    context.RequireState(counts, D12.ResourceStates.UnorderedAccess);
                    context.RequireState(visible, D12.ResourceStates.UnorderedAccess);
                    context.States.Flush();
                    list.SetPipelineState(cull);
                    list.Dispatch((uint)(items.Count + 63) / 64, 1, 1);
                }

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
                list.SetGraphicsRootSignature(indirect.DrawRoot);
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

        /// <param name="corrected">The GPU will correct the depth of the cascades.</param>
        private ulong WriteFrame(DeviceContext context, Shadowmap shadowmap, Vector4 wind, int visibleStride, bool corrected)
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
            if (corrected)
            {
                shadowmap.UseGpuConstants(context, device, row, wind);
                return shadowmap.ConstantsAddress;
            }
            var bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<FrameRow>(in row));
            // The shaders index the cascades and groups. For threads that have ended already, WARP still reads with whatever
            // is left in the index, anywhere in the most a constant buffer can hold, and loses the device where no memory is.
            bytes.CopyTo(context.AllocateConstants(MaximumConstants, out var address));
            return address;
        }

        private void Ensure(ref Buffer? buffer, int count, int stride)
        {
            if (buffer?.Description.SizeInBytes == checked(count * stride))
            {
                return;
            }
            buffer?.Dispose();
            buffer = null;
            buffer = CreateTable(device, count, stride);
        }

        /// <summary>Makes a table larger if it has too little room. It loses its contents then.</summary>
        internal static void Grow(Device device, ref Buffer? buffer, int count, int stride)
        {
            if (buffer != null && buffer.Description.SizeInBytes >= (long)count * stride)
            {
                return;
            }
            buffer?.Dispose();
            buffer = null;
            buffer = CreateTable(device, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 256)), stride);
        }

        internal static Buffer CreateTable(Device device, int count, int stride)
        {
            return new Buffer(device, checked(count * stride), ResourceUsage.Default, BindFlags.UnorderedAccess | BindFlags.ShaderResource, CpuAccessFlags.None,
                ResourceOptionFlags.BufferStructured, stride);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            World?.Dispose();
            Culler.Dispose();
            foreach (var model in models)
            {
                if (model.Renderable.GpuModel == model)
                {
                    model.Renderable.GpuModel = null;
                }
                foreach (var mesh in model.Meshes)
                {
                    if (mesh != null)
                    {
                        ForgetSeen(mesh);
                        if (mesh.Geometry.GpuMesh == mesh)
                        {
                            mesh.Geometry.GpuMesh = null;
                        }
                    }
                }
            }
            foreach (var (slot, _) in textures.Values)
            {
                device.ImmediateContext.Textures.Free(slot);
            }
            textures.Clear();
            FreeShadowTexture();
            comparison?.Dispose();
            entityDraws.Dispose();
            constants.Dispose();
            bounds.Dispose();
            drawCommands?.Dispose();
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
