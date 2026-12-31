using System;
using System.Collections.Generic;
using System.Numerics;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Vector3 = SharpDX.Vector3;

namespace CodeWalker.Rendering
{
    /// <summary>Settings of the view that decide who draws an entity, the CPU or the GPU.</summary>
    internal readonly record struct WorldOptions(bool Lights, bool ModelLights, bool Particles, rmcDrawable? Selected);

    /// <summary>
    /// All entities that are loaded, in tables from which the GPU picks what is drawn. The tables follow what is reported
    /// and what is loaded, so nobody looks at each entity in each frame. What the GPU cannot draw is special: the CPU finds
    /// out itself which of those are visible, and the GPU follows it there.
    /// Belongs to the <see cref="GpuScene"/> of a world view. Only the thread that renders may use it.
    /// </summary>
    internal sealed partial class GpuWorld : IDisposable
    {
        public const int MaximumArchetypes = 1 << 16;
        public const int MaximumPages = 1 << 14;
        private const int MaximumParts = 1 << 20;

        private readonly Device device;
        private readonly GpuScene scene;
        private readonly ShaderManager shaders;
        private readonly SceneTable<NodeRow> nodes;
        private readonly SceneTable<PageRow> pages;
        private readonly SceneTable<ArchetypeRow> archetypes;
        private readonly SceneTable<PartRow> parts;
        private readonly RangeAllocator partRanges = new();
        private readonly List<ArchetypeNode> dirtyArchetypes = [];
        private readonly HashSet<ArchetypeNode> known = [];
        private ArchetypeNode?[] archetypeOwners = new ArchetypeNode?[64];
        private WorldOptions options;
        private Dictionary<uint, TimecycleMod>? modifiers;
        private HashSet<uint> hidden = [];
        private int batches;
        private int residentParts;
        private int partsVersion;
        private bool disposed;

        /// <summary>What went wrong while the tree was changed, where nobody expects an exception.</summary>
        private Exception? failure;

        public readonly WorldTree Tree;

        /// <summary>The GPU picks what is drawn in this frame.</summary>
        public bool IsPicking { get; set; }

        /// <summary>Changes whenever something else is drawn by the CPU than before, or a model comes or goes.</summary>
        public int Division { get; private set; }

        /// <summary>Nodes whose rows were made again and that have a model which is not there yet.</summary>
        public readonly List<SceneNode> Waiting = [];

        /// <summary>Archetypes whose model went away, or of whose model something did.</summary>
        public readonly List<ArchetypeNode> Unsettled = [];

        /// <summary>Whether something was reported or loaded since the last frame.</summary>
        public bool HasNews { get; private set; }

        /// <summary>Whether there is room for all that could be drawn.</summary>
        public bool Fits => residentParts <= MaximumItems - 256 && Tree.Order.Pages <= MaximumPages;

        /// <summary>For tests: how many entities the CPU has looked at in this frame.</summary>
        public int Touched { get; set; }

        internal SceneTable<NodeRow> Nodes => nodes;
        internal SceneTable<ArchetypeRow> Archetypes => archetypes;
        internal SceneTable<PartRow> Parts => parts;
        internal SceneTable<PageRow> Pages => pages;
        internal int ResidentParts => residentParts;

        public GpuWorld(Device device, GpuScene scene, ShaderManager shaders, int capacity = 4096)
        {
            this.device = device;
            this.scene = scene;
            this.shaders = shaders;
            nodes = new SceneTable<NodeRow>(device, capacity, GpuScene.MaximumEntities, scene.Entities.Slots);
            pages = new SceneTable<PageRow>(device, 16, MaximumPages);
            archetypes = new SceneTable<ArchetypeRow>(device, 256, MaximumArchetypes);
            parts = SceneTable<PartRow>.CreatePlaced(device, 1024, MaximumParts);
            compute = new GpuCompute(device);
            sorter = new GpuSorter(device, compute);
            readback = new ReadbackRing(device, ResultCount * sizeof(uint));
            Tree = new WorldTree(CreatePage, DeletePage);
            Tree.Added += Add;
            Tree.Removed += Remove;
            scene.Updated = Update;
            scene.Releasing = Release;
        }

        // ---- the tree ----

        private bool Try(Action action)
        {
            if (disposed || failure != null)
            {
                return false;
            }
            try
            {
                action();
                return true;
            }
            catch (Exception ex)
            {
                failure = ex;
                return false;
            }
        }

        private int CreatePage()
        {
            var slot = 0;
            Try(() => slot = pages.Add(emptyPage));
            return slot;
        }

        private static readonly PageRow emptyPage = CreateEmptyPage();

        // A row of zeros would list the first of all nodes.
        private static PageRow CreateEmptyPage()
        {
            PageRow row = default;
            ((Span<uint>)row).Fill(NodeRow.None);
            return row;
        }

        private void DeletePage(OrderPage page)
        {
            Try(() => pages.Remove(page.Slot, emptyPage));
        }

        private void Add(SceneNode node)
        {
            Try(() =>
            {
                node.Slot = scene.Entities.Add(default);
                scene.EntityDraws.Place(node.Slot, default);
                nodes.Place(node.Slot, default);
            });
        }

        private void Remove(SceneNode node)
        {
            Try(() =>
            {
                SetArchetype(node, null);
                nodes.Set(node.Slot, default);
                scene.EntityDraws.Set(node.Slot, default);
                scene.Entities.Remove(node.Slot, default);
                node.Slot = -1;
            });
        }

        // ---- what was changed ----

        /// <summary>
        /// Brings the tables up to date with all that was reported and loaded since the last frame.
        /// </summary>
        public void BeginFrame(in WorldOptions options, Dictionary<uint, TimecycleMod>? modifiers, Dictionary<uint, YmapEntityDef> hide)
        {
            AtStep?.Invoke(WorldStep.Begin);
            Touched = 0;
            HasNews = false;
            if (this.options != options)
            {
                var selected = this.options.Selected;
                this.options = options;
                if (selected != options.Selected)
                {
                    foreach (var model in scene.Models)
                    {
                        if (model.Renderable.Key == selected || model.Renderable.Key == options.Selected)
                        {
                            Update(model);
                        }
                    }
                }
                foreach (var archetype in known)
                {
                    Refresh(archetype);
                }
                TouchAll();
            }
            if (this.modifiers != modifiers)
            {
                this.modifiers = modifiers;
                TouchAll();
            }
            if (hidden.Count > 0 || hide.Count > 0)
            {
                Hide(hide);
            }
            Update();
        }

        /// <summary>Looks at all that was reported.</summary>
        public void Update()
        {
            scene.UpdateReported();
            HasNews |= Tree.Dirty.Count > 0;
            while (Tree.TryGetReport(out var report))
            {
                HasNews = true;
                if (report is SceneNode node)
                {
                    node.Heard();
                    Tree.Touch(node);
                    TouchContents(node);
                }
                else if (report is ArchetypeNode archetype)
                {
                    archetype.Heard();
                    if (!archetype.IsDirty)
                    {
                        archetype.IsDirty = true;
                        dirtyArchetypes.Add(archetype);
                    }
                }
            }
            foreach (var archetype in dirtyArchetypes)
            {
                archetype.IsDirty = false;
                if (archetype.Slot < 0)
                {
                    continue;
                }
                Refresh(archetype);
                foreach (var user in archetype.Users)
                {
                    Tree.Touch(user);
                    TouchContents(user);
                }
                if (archetype.Renderable != null)
                {
                    Edited.Add(archetype); // another model may belong to it now
                }
            }
            dirtyArchetypes.Clear();
            for (var i = 0; i < Tree.Dirty.Count; i++) // others can be added meanwhile
            {
                var node = Tree.Dirty[i];
                node.IsDirty = false;
                if (node.Slot >= 0)
                {
                    Refresh(node);
                }
            }
            Tree.Dirty.Clear();
            ThrowIfFailed();
        }

        /// <summary>Archetypes that were edited, and whose model has to be looked up again.</summary>
        public readonly List<ArchetypeNode> Edited = [];

        public void ThrowIfFailed()
        {
            if (failure != null)
            {
                throw new InvalidOperationException(failure.Message, failure);
            }
        }

        private void TouchAll()
        {
            foreach (var archetype in known)
            {
                foreach (var user in archetype.Users)
                {
                    Tree.Touch(user);
                }
            }
        }

        // The light inside depends on the rooms, and who is inside on more.
        private void TouchContents(SceneNode node)
        {
            if (node.Contents is { } interior)
            {
                interior.IsDirty = true;
                foreach (var inside in interior.Nodes)
                {
                    Tree.Touch(inside);
                }
            }
        }

        private void Hide(Dictionary<uint, YmapEntityDef> hide)
        {
            if (hidden.SetEquals(hide.Keys))
            {
                return;
            }
            var changed = new HashSet<uint>(hidden);
            changed.SymmetricExceptWith(hide.Keys);
            hidden = [.. hide.Keys];
            foreach (var archetype in known)
            {
                foreach (var user in archetype.Users)
                {
                    if (changed.Contains(user.Entity.EntityHash))
                    {
                        Tree.Touch(user);
                    }
                }
            }
        }

        // ---- rows ----

        private void Refresh(SceneNode node)
        {
            Touched++;
            node.Heard();
            var entity = node.Entity;
            SetArchetype(node, entity.Archetype);
            var archetype = entity.Archetype;
            ref var definition = ref entity._CEntityDef;
            scene.Entities.Set(node.Slot, new EntityRow
            {
                Position = entity.Position,
                Radius = archetype?.BSRadius ?? 0,
                Orientation = entity.Orientation,
                Scale = entity.Scale,
                SphereCentre = entity.BSCenter,
            });
            scene.EntityDraws.Set(node.Slot, new EntityDrawRow
            {
                Tint = definition.tintValue | (entity.MloParent != null ? EntityDrawRow.Interior : 0),
                Ambient = InteriorLighting.GetAmbientScale(archetype, entity, modifiers),
                Boxes = entity.HasLights ? 2u : 1u, // as in RenderLodManager.EntityInFrustum
                BoxCentre = entity.BBCenter,
                BoxExtent = entity.BBExtent,
                LightsCentre = entity.LightsBBCenter,
                LightsExtent = entity.LightsBBExtent,
            });
            var flags = NodeRow.Used | (uint)Math.Min((uint)definition.lodLevel, 15) << NodeRow.LevelShift;
            if (node.Children > 0 && node.Children >= definition.numChildren)
            {
                flags |= NodeRow.Complete;
            }
            if (node.Interior != null)
            {
                flags |= NodeRow.Interior;
            }
            if (entity.IsMlo)
            {
                flags |= NodeRow.Mlo;
            }
            if (archetype != null && Renderer.IsProxy(entity, archetype))
            {
                flags |= NodeRow.Proxy;
            }
            if (hidden.Contains(entity.EntityHash))
            {
                flags |= NodeRow.Hidden;
            }
            if (!DrawsParts(entity))
            {
                flags |= NodeRow.Old;
            }
            nodes.Set(node.Slot, new NodeRow
            {
                LodDist = entity.LodDist,
                ChildLodDist = entity.ChildLodDist,
                Parent = node.Parent == null ? NodeRow.None : (uint)node.Parent.Slot,
                Archetype = node.Archetype == null ? NodeRow.None : (uint)node.Archetype.Slot,
                BoxMin = entity.BBMin,
                BoxMax = entity.BBMax,
                Flags = flags,
            });
            if (node.Page != null)
            {
                node.Page.Bounds = null;
            }
            UpdateSpecial(node);
            Tree.UpdateIncomplete(node);
            if (node.Archetype is { Renderable: null })
            {
                Waiting.Add(node);
            }
        }

        /// <summary>Whether the GPU can draw the parts of the model for an entity.</summary>
        public static bool DrawsParts(YmapEntityDef entity)
        {
            return !entity.IsMlo && entity._CEntityDef.tintValue < EntityDrawRow.Interior;
        }

        private void UpdateSpecial(SceneNode node)
        {
            var entity = node.Entity;
            var special = entity.IsMlo || !DrawsParts(entity) || (options.Lights && entity.HasLights) || (options.Particles && HasParticles(entity.Extensions)) || node.Archetype is { IsSpecial: true };
            if (special != node.Special)
            {
                Tree.SetSpecial(node, special);
                Division++;
            }
        }

        private static bool HasParticles(MetaWrapper[]? extensions)
        {
            foreach (var extension in extensions ?? [])
            {
                if (extension is MCExtensionDefParticleEffect { Data.fxType: 0 })
                {
                    return true;
                }
            }
            return false;
        }

        private void SetArchetype(SceneNode node, Archetype? archetype)
        {
            if (node.Archetype?.Archetype == archetype)
            {
                return;
            }
            InvalidateParts(node);
            if (node.Archetype is { } old)
            {
                Count(old, -1);
                var last = old.Users[^1];
                old.Users[node.UserIndex] = last;
                last.UserIndex = node.UserIndex;
                old.Users.RemoveAt(old.Users.Count - 1);
                node.Archetype = null;
                if (old.Users.Count == 0)
                {
                    Forget(old);
                }
            }
            if (archetype != null && GetNode(archetype) is { } found)
            {
                node.Archetype = found;
                node.UserIndex = found.Users.Count;
                found.Users.Add(node);
                Count(found, 1);
            }
        }

        private ArchetypeNode? GetNode(Archetype archetype)
        {
            if (Find(archetype) is { } node)
            {
                return node;
            }
            if (archetype.Observer != null)
            {
                throw new InvalidOperationException("An archetype is shown by another world view as well.");
            }
            node = new ArchetypeNode(Tree, archetype) { Slot = archetypes.Add(default) };
            if (node.Slot >= archetypeOwners.Length)
            {
                Array.Resize(ref archetypeOwners, Math.Max(node.Slot + 1, archetypeOwners.Length * 2));
            }
            archetypeOwners[node.Slot] = node;
            known.Add(node);
            archetype.Observer = node;
            Refresh(node);
            return node;
        }

        public IReadOnlyCollection<ArchetypeNode> GetArchetypes()
        {
            return known;
        }

        public ArchetypeNode? Find(Archetype? archetype)
        {
            return archetype?.Observer is ArchetypeNode node && node.Tree == Tree ? node : null;
        }

        private void Forget(ArchetypeNode archetype)
        {
            SetRenderable(archetype, null);
            archetype.Archetype.Observer = null;
            known.Remove(archetype);
            archetypeOwners[archetype.Slot] = null;
            archetypes.Remove(archetype.Slot, default);
            archetype.Slot = -1;
        }

        private void Refresh(ArchetypeNode node)
        {
            var archetype = node.Archetype;
            var row = new ArchetypeRow();
            if (node.Model is { } model)
            {
                row.FirstPart = (uint)model.FirstPart;
                row.PartCount = (uint)model.Parts.Count;
            }
            if (node.Renderable != null)
            {
                row.Flags |= ArchetypeRow.Ready;
            }
            if (archetype.Type == MetaName.CTimeArchetypeDef)
            {
                row.Flags |= ArchetypeRow.Timed;
                for (var hour = 0; hour < 24; hour++)
                {
                    if (archetype.IsActive(hour))
                    {
                        row.Hours |= 1u << hour;
                    }
                }
            }
            archetypes.Set(node.Slot, row);

            var special = IsSpecial(node) || (options.Particles && HasParticles(archetype.Extensions));
            if (special != node.IsSpecial)
            {
                node.IsSpecial = special;
                foreach (var user in node.Users)
                {
                    UpdateSpecial(user);
                }
            }
        }

        private bool IsSpecial(ArchetypeNode node)
        {
            if (node.Renderable is not { } renderable || node.Model is not { } model)
            {
                return false;
            }
            return model.HasLeftovers
                || (options.ModelLights && HasLights(renderable))
                || (renderable.Key as FragDrawable)?.OwnerFragment?.DrawableCloth != null
                || renderable.Key == options.Selected;
        }

        private static bool HasLights(Renderable renderable)
        {
            return renderable.Lights is { Length: > 0 } // or some were added since then
                || (renderable.Key as gtaDrawable)?.Lights?.data_items is { Length: > 0 }
                || (renderable.Key as FragDrawable)?.OwnerFragment?.LightAttributes.data_items is { Length: > 0 };
        }

        // ---- models ----

        /// <summary>Says what an archetype looks like from now on.</summary>
        /// <param name="renderable">Null if it cannot be drawn yet.</param>
        public void SetRenderable(ArchetypeNode node, Renderable? renderable)
        {
            if (node.Renderable == renderable && node.Model == renderable?.GpuModel)
            {
                return;
            }
            Count(node, -node.Users.Count);
            node.Model?.Archetypes.Remove(node);
            node.Renderable = renderable;
            node.Model = null;
            if (renderable != null)
            {
                var model = scene.GetModel(renderable);
                model.Archetypes.Add(node);
                node.Model = model;
            }
            Count(node, node.Users.Count);
            InvalidateParts(node);
            Refresh(node);
            Division++;
        }

        // The models were compared with their geometries.
        private void Update(GpuModel model)
        {
            if (disposed)
            {
                return;
            }
            Unsettle(model);
            var renderable = model.Renderable;
            var eligible = renderable.GpuEligible && renderable.Key != options.Selected;
            found.Clear();
            leftBatches.Clear();
            var leftovers = false;
            var index = 0;
            foreach (var part in renderable.HDModels)
            {
                var final = scene.RenderProxies || (part.Mask & 1) != 0;
                foreach (var geometry in part.Geometries)
                {
                    var mesh = index < model.Meshes.Count ? model.Meshes[index] : null;
                    index++;
                    if (!final || geometry.disableRendering || geometry.DrawableGeom == null)
                    {
                        continue; // not drawn by anybody
                    }
                    if (eligible && mesh is { Shape: not null } && mesh.Is(geometry))
                    {
                        found.Add(mesh);
                    }
                    else
                    {
                        leftovers = true;
                        leftBatches.Add(ShaderManager.GetBatchKey(geometry));
                    }
                }
            }
            if (leftBatches.Count > 0)
            {
                // What the CPU draws comes before or after the entity's other meshes in a batch, and not between them.
                found.RemoveAll(mesh => leftBatches.Contains((mesh.Bucket, GetKey(mesh))));
            }
            var same = leftovers == model.HasLeftovers && found.Count == model.Parts.Count;
            for (var i = 0; same && i < found.Count; i++)
            {
                same = found[i] == model.Parts[i] && found[i].Batch is { Removed: false };
            }
            if (same)
            {
                return;
            }
            SetParts(model, found, leftovers);
        }

        private void Unsettle(GpuModel model)
        {
            foreach (var archetype in model.Archetypes)
            {
                if (archetype.IsSettled)
                {
                    archetype.IsSettled = false;
                    Unsettled.Add(archetype);
                }
            }
        }

        private readonly List<GpuMesh> found = [];
        private readonly HashSet<(int, ShaderKey)> leftBatches = [];

        private static ShaderKey GetKey(GpuMesh mesh)
        {
            return new ShaderKey { ShaderName = mesh.ShaderName, ShaderFile = mesh.ShaderFile };
        }

        private void SetParts(GpuModel model, List<GpuMesh> meshes, bool leftovers)
        {
            foreach (var archetype in model.Archetypes)
            {
                Count(archetype, -archetype.Users.Count);
            }
            foreach (var mesh in model.Parts)
            {
                mesh.IsPart = false;
            }
            model.Parts.Clear();
            model.Parts.AddRange(meshes);
            model.HasLeftovers = leftovers;
            if (meshes.Count > model.PartCapacity)
            {
                FreeParts(model);
                model.PartCapacity = (int)BitOperations.RoundUpToPowerOf2((uint)meshes.Count);
                model.FirstPart = partRanges.Allocate(model.PartCapacity);
            }
            for (var i = 0; i < meshes.Count; i++)
            {
                var mesh = meshes[i];
                mesh.IsPart = true;
                if (mesh.Batch is not { Removed: false } batch)
                {
                    mesh.Batch = batch = shaders.GetBatch(mesh.Bucket, GetKey(mesh));
                }
                if (batch.WorldIndex < 0)
                {
                    batch.WorldIndex = batches++;
                    batch.WorldShape = mesh.Shape;
                }
                parts.Place(model.FirstPart + i, new PartRow { Mesh = (uint)mesh.Slot | (mesh.CastsShadow ? PartRow.CastsShadow : 0), Batch = (uint)batch.WorldIndex });
            }
            foreach (var archetype in model.Archetypes)
            {
                Count(archetype, archetype.Users.Count);
                InvalidateParts(archetype);
                Refresh(archetype);
            }
            Division++;
        }

        private void FreeParts(GpuModel model)
        {
            if (model.PartCapacity > 0)
            {
                partRanges.Free(model.FirstPart, model.PartCapacity);
                (model.FirstPart, model.PartCapacity) = (0, 0);
            }
        }

        private void Release(GpuModel model)
        {
            if (disposed)
            {
                return;
            }
            Unsettle(model);
            foreach (var archetype in model.Archetypes.ToArray())
            {
                SetRenderable(archetype, null);
            }
            foreach (var mesh in model.Parts)
            {
                mesh.IsPart = false;
            }
            model.Parts.Clear();
            FreeParts(model);
        }

        // ---- how much there can be to draw ----

        private void Count(ArchetypeNode archetype, int users)
        {
            if (archetype.Model is not { } model || users == 0)
            {
                return;
            }
            model.Users += users;
            foreach (var mesh in model.Parts)
            {
                mesh.Batch!.Resident += users;
                residentParts += users;
                if (mesh.CastsShadow)
                {
                    scene.Reserve(mesh, model.Users);
                }
            }
        }

        private void InvalidateParts(ArchetypeNode archetype)
        {
            foreach (var user in archetype.Users)
            {
                InvalidateParts(user);
            }
        }

        // It is drawn at its own place, or at that of a child.
        private void InvalidateParts(SceneNode node)
        {
            partsVersion++;
            if (node.Page != null)
            {
                node.Page.Parts = null;
            }
            for (var child = node.FirstChild; child != null; child = child.Next)
            {
                if (child.Page != null)
                {
                    child.Page.Parts = null;
                }
            }
        }

        private int CountParts(OrderPage page, ShaderBatch batch)
        {
            if (page.Parts == null)
            {
                page.Parts = [];
                countedParents.Clear();
                foreach (var node in page.Nodes)
                {
                    if (node == null)
                    {
                        continue;
                    }
                    Add(page.Parts, node);
                    if (node.Parent != null && countedParents.Add(node.Parent))
                    {
                        Add(page.Parts, node.Parent);
                    }
                }
            }
            return page.Parts.GetValueOrDefault(batch);

            static void Add(Dictionary<ShaderBatch, int> counts, SceneNode node)
            {
                foreach (var mesh in node.Archetype?.Model?.Parts ?? [])
                {
                    System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(counts, mesh.Batch!, out _)++;
                }
            }
        }
        private readonly HashSet<SceneNode> countedParents = [];

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Tree.Clear();
            foreach (var archetype in known)
            {
                archetype.Archetype.Observer = null;
            }
            known.Clear();
            scene.Updated = null;
            scene.Releasing = null;
            foreach (var bucket in shaders.RenderBuckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    (batch.Resident, batch.WorldIndex, batch.PagePartsVersion) = (0, -1, -1);
                }
            }
            nodes.Dispose();
            pages.Dispose();
            archetypes.Dispose();
            parts.Dispose();
            DisposePasses();
        }
    }
}
