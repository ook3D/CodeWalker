using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Vector3 = SharpDX.Vector3;

namespace CodeWalker.Rendering
{
    // The world view when the GPU picks what is drawn. The CPU still loads the models, and walks down to those entities that
    // the GPU cannot draw. The walk over all entities in RenderWorld takes over if any of this fails.
    public partial class Renderer
    {
        private const int AskedFrames = 8; //longer than it takes until the GPU says what it needs
        private const int IdleInteriorFrames = 600;
        private const int MaximumWalks = 8;

        /// <summary>For tests: the CPU picks what is drawn, as it does when the GPU cannot.</summary>
        internal bool PicksOnCpu { get; set; }

        /// <summary>Whether the GPU has picked in this frame, or is about to.</summary>
        internal bool PickedOnGpu { get; private set; }

        private GpuWorld? world;
        private int worldFrame;
        private bool preparing;

        // models
        private readonly Dictionary<Archetype, Renderable?> foundRenderables = new();
        private readonly List<(uint Hash, Renderable Renderable)> newRenderables = new();
        private readonly HashSet<ArchetypeNode> waitingArchetypes = new();
        private readonly List<ArchetypeNode> neededArchetypes = new();
        private readonly List<ArchetypeNode> soonArchetypes = new();
        private readonly HashSet<SceneNode> checkedGroups = new();
        private int seenNeeds = -1;
        private int neededCursor;
        private int soonCursor;
        private (bool Wait, bool Textures, int Files) modelSettings;
        private (bool Proxies, int Batches, int Edits) meshSettings;

        // what the CPU draws itself
        private readonly List<(int Key, SceneNode Node, Renderable Renderable)> specials = new();
        private readonly List<SceneNode> pickedMlos = new();
        private readonly List<YmapEntityDef> pickedLights = new();
        private readonly List<SceneNode> interiors = new();
        private bool withoutParts; //the GPU draws the parts of the model

        //the entities that are drawn in place of children that are not loaded, with the first of those that are shown
        private readonly Dictionary<YmapEntityDef, YmapEntityDef> parentPlaces = new();
        private bool geometryOnly; //all but the geometries was done already in this frame

        private bool RendersDrawableBounds => (rendercollisionmeshes || (SelectionMode == MapSelectionMode.Collision)) && rendercollisionmeshlayerdrawable;

        private bool IsReady(Renderable? renderable)
        {
            return (renderable != null) && renderable.IsLoaded && (renderable.AllTexturesLoaded || !waitforchildrentoload);
        }

        private void BeginWorld()
        {
            worldFrame++;
            PickedOnGpu = false;
            shaders.PickOnCpu = PickAgain;
            GpuWorld? current = null;
            if (shaders.GpuScene is { } scene)
            {
                try
                {
                    current = scene.CreateWorld();
                }
                catch (Exception ex) when (ex is not DeviceLostException)
                {
                    shaders.StopGpuDriven(ex);
                }
            }
            if (world != current)
            {
                ForgetWorld();
                foundRenderables.Clear();
                world = current;
            }
            LodManager.Tree = world?.Tree;
        }

        /// <summary>Nothing of the scene may stay in memory after it was given up.</summary>
        private void ForgetWorld()
        {
            world = null;
            LodManager.Tree = null;
            waitingArchetypes.Clear();
            neededArchetypes.Clear();
            soonArchetypes.Clear();
            interiors.Clear();
            checkedGroups.Clear();
            textureUsers.Clear();
            specials.Clear();
            pickedMlos.Clear();
            pickedLights.Clear();
            seenNeeds = -1;
            modelSettings = default;
            meshSettings = default;
        }

        private void EndWorld()
        {
            specials.Clear();
            pickedMlos.Clear();
            pickedLights.Clear();
            ForgetPendingRenders();
        }

        /// <summary>Lets the GPU pick what is drawn, and draws what it cannot.</summary>
        /// <returns>False if the CPU has to pick.</returns>
        private bool TryPickOnGpu(IEnumerable<Entity>? spaceEnts)
        {
            if (world == null)
            {
                return false;
            }
            try
            {
                preparing = true;
                if (!PrepareWorld(world, spaceEnts))
                {
                    return false;
                }
                shaders.BeginPicking(world);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                ForgetWorld();
                shaders.StopGpuDriven(ex);
                return false;
            }
            finally
            {
                preparing = false;
            }
            PickedOnGpu = true;
            FrameBenchmark.Lap(FramePhase.LodUpdate);

            foreach (var mlo in pickedMlos)
            {
                VisibleMlos.Add(mlo.Entity);
                interiorLighting.Consider(mlo.Entity, camera.Position);
            }
            LodManager.ForgetVisible();
            foreach (var entity in pickedLights)
            {
                foreach (var light in entity.Lights ?? [])
                {
                    LodManager.VisibleLights.Add(light);
                }
            }
            LodManager.UpdateLights();
            InvalidateLodLights();
            LodManager.CheckIncomplete(world.Tree.Incomplete, 64);

            foreach (var (key, node, renderable) in specials)
            {
                var entity = node.Entity;
                RenderEntities.Add(entity);
                if (!HideEntities.ContainsKey(entity.EntityHash))
                {
                    shaders.WorldKey = key;
                    withoutParts = GpuWorld.DrawsParts(entity);
                    RenderArchetype(entity.Archetype, entity, renderable, false);
                }
            }
            withoutParts = false;
            shaders.WorldKey = GpuWorld.KeyAfter;
            foreach (var entity in spaceEnts ?? [])
            {
                if (entity.EntityDef is not { } definition)
                {
                    continue; //nothing to render...
                }
                definition.Distance = (definition.Position - camera.Position).Length();
                if (GetArchetypeRenderable(definition.Archetype) is { } renderable)
                {
                    RenderEntities.Add(definition);
                    if (!HideEntities.ContainsKey(definition.EntityHash))
                    {
                        RenderArchetype(definition.Archetype, definition, renderable, false);
                    }
                }
            }
            FrameBenchmark.Entities = RenderEntities.Count;
            FrameBenchmark.Lap(FramePhase.EntitySubmit);
            return true;
        }

        // The rest of the frame stays as it is, but the geometries that the GPU was to draw are missing.
        private void PickAgain()
        {
            renderworldentities.Clear();
            RequiredParents.Clear();
            RenderEntities.Clear();
            parentPlaces.Clear();
            entitiesOutOfView.Clear();
            VisibleMlos.Clear();
            PickedOnGpu = false;
            geometryOnly = true;
            shaders.WorldKey = GpuWorld.KeyBefore + 1;
            try
            {
                PickWorld(null, true);
            }
            finally
            {
                geometryOnly = false;
                entityInView = false;
                shaders.WorldKey = GpuWorld.KeyAfter;
            }
        }

        /// <summary>Where the GPU would have drawn an entity.</summary>
        private int GetWorldKey(YmapEntityDef entity)
        {
            var key = shaders.WorldKey;
            var tree = world?.Tree;
            if (parentPlaces.TryGetValue(entity, out var child))
            {
                if (tree?.Find(child) is { Page: not null } place)
                {
                    key = GpuWorld.GetKey(place) + GpuWorld.KeyParent;
                }
            }
            else if (tree?.Find(entity) is { Page: not null } node)
            {
                key = node.Contents is { } interior ? GpuWorld.GetKey(interior) : GpuWorld.GetKey(node);
            }
            return Math.Max(key, shaders.WorldKey); //they have to ascend
        }

        // ---- what is drawn by whom ----

        /// <summary>Does all that can fail, and changes nothing that the CPU path needs.</summary>
        private bool PrepareWorld(GpuWorld world, IEnumerable<Entity>? spaceEnts)
        {
            var tree = world.Tree;
            ForgetInteriors(tree);
            world.BeginFrame(new WorldOptions(renderlights, renderlights && shaders.deferred, renderparticlefx, SelectedDrawable), weather.TimecycleMods?.Dict, HideEntities);
            if (tree.IsIrregular && world.HasNews)
            {
                tree.Rebuild(LodManager);
                world.Update();
            }
            UpdateModels(world);
            if (PicksOnCpu || !renderentities || (boundsmode != BoundsShaderMode.None) || RendersDrawableBounds || renderskeletons || SelectionFlagsTestAll
                || (SelectionMode is MapSelectionMode.EntityExtension or MapSelectionMode.ArchetypeExtension) || tree.IsIrregular || !world.Fits)
            {
                world.Waiting.Clear(); //the CPU asks for what it needs
                AddBatches();
                return false;
            }

            world.ReadResults();
            world.BeginPages();
            FindModels(world);
            foreach (var entity in spaceEnts ?? [])
            {
                GetArchetypeRenderable(entity.EntityDef?.Archetype);
            }
            AddBatches();
            for (var i = 0; i < MaximumWalks; i++)
            {
                var division = world.Division;
                world.ClearChoice();
                if (!FindSpecials(world))
                {
                    return false;
                }
                CheckWaiting(world);
                AddBatches();
                world.Update();
                if (world.Division == division) //or somebody else draws something now
                {
                    specials.Sort((a, b) => a.Key.CompareTo(b.Key));
                    world.SetFrame(GetWorldFrame());
                    return true;
                }
            }
            return false;
        }

        private WorldFrameRow GetWorldFrame()
        {
            var view = camera.ViewFrustum;
            var (roots, children) = LodManager.GetLevels();
            var row = new WorldFrameRow
            {
                Plane0 = GpuScene.GetPlane(view, 0),
                Plane1 = GpuScene.GetPlane(view, 1),
                Plane2 = GpuScene.GetPlane(view, 2),
                Plane3 = GpuScene.GetPlane(view, 3),
                Plane4 = GpuScene.GetPlane(view, 4),
                FrustumPosition = view.Position,
                CameraPosition = LodManager.Position,
                LodDistMult = LodManager.LodDistMult,
                MapViewDist = LodManager.MapViewDist,
                HourBit = 1u << (Math.Max((int)timeofday, 0) % 24),
                RootLevels = roots,
                ChildLevels = children,
            };
            row.Flags = (MapViewEnabled ? WorldFrameRow.Map : 0) | (CullsInteriors ? WorldFrameRow.CullInside : 0) | (renderproxies ? WorldFrameRow.Proxies : 0) | (rendertimedents ? WorldFrameRow.Timed : 0)
                | (rendertimedentsalways ? WorldFrameRow.TimedAlways : 0) | (waitforchildrentoload ? WorldFrameRow.Wait : 0);
            return row;
        }

        private bool CullsInteriors => !camera.IsMapView && !camera.IsOrthographic; //only frustum cull interior entities in perspective view

        /// <summary>Finds what is visible of the entities that the GPU cannot draw, or not all of it.</summary>
        /// <returns>False if the CPU has to pick everything.</returns>
        private bool FindSpecials(GpuWorld world)
        {
            specials.Clear();
            pickedMlos.Clear();
            pickedLights.Clear();
            var tree = world.Tree;
            foreach (var root in tree.SpecialRoots)
            {
                world.Touched++;
                if (LodManager.IsIn(root.Entity))
                {
                    FindSpecials(world, root);
                }
                else
                {
                    world.Decide(root, false, false);
                }
            }

            pickedMlos.Sort((a, b) => GpuWorld.GetKey(a).CompareTo(GpuWorld.GetKey(b)));
            foreach (var mlo in pickedMlos)
            {
                if (mlo.Contents is null or { IsDirty: true })
                {
                    if (!tree.Fill(mlo))
                    {
                        return false;
                    }
                    if (!interiors.Contains(mlo))
                    {
                        interiors.Add(mlo);
                    }
                }
            }
            world.Update();
            foreach (var mlo in pickedMlos)
            {
                var interior = mlo.Contents!;
                interior.LastFrame = worldFrame;
                world.AddPages(interior);
                AddSpecial(GpuWorld.GetKey(interior), mlo);
                foreach (var node in interior.Specials)
                {
                    world.Touched++;
                    if (IsShownInside(node.Entity))
                    {
                        AddSpecial(GpuWorld.GetKey(node), node);
                    }
                }
            }
            return true;
        }

        private void FindSpecials(GpuWorld world, SceneNode node)
        {
            world.Touched++;
            var entity = node.Entity;
            var isOpen = LodManager.IsOpen(entity);
            world.Decide(node, true, isOpen);
            if (isOpen)
            {
                for (var child = node.FirstChild; child != null; child = child.Next)
                {
                    if (child.Special || child.SpecialBelow > 0)
                    {
                        FindSpecials(world, child);
                    }
                }
                if (node.Special && waitforchildrentoload)
                {
                    FindPlace(world, node);
                }
                return;
            }
            if (!node.Special || !LodManager.IsInView(entity))
            {
                return;
            }
            if (renderlights && entity.HasLights)
            {
                pickedLights.Add(entity);
            }
            if (!RenderIsEntityFinalRender(entity))
            {
                return;
            }
            if (!entity.IsMlo)
            {
                AddSpecial(GpuWorld.GetKey(node), node);
            }
            else if (renderinteriors && (entity.MloInstance != null))
            {
                pickedMlos.Add(node);
            }
        }

        // It is still drawn, with the first of its children, while one of them is not loaded.
        private void FindPlace(GpuWorld world, SceneNode parent)
        {
            if (!IsMissingChild(parent))
            {
                return;
            }
            for (var child = parent.FirstChild; child != null; child = child.Next)
            {
                world.Touched++;
                var isOpen = LodManager.IsOpen(child.Entity);
                world.Decide(child, true, isOpen);
                if (!isOpen && TakesPlace(child.Entity))
                {
                    AddSpecial(GpuWorld.GetKey(child) + GpuWorld.KeyParent, parent);
                    return;
                }
            }
        }

        /// <summary>Whether an entity that shows itself, and not its children, is waited for by its parent.</summary>
        private bool TakesPlace(YmapEntityDef entity)
        {
            return !entity.IsMlo && RenderIsEntityFinalRender(entity) && LodManager.IsInView(entity);
        }

        private bool IsShownInside(YmapEntityDef entity)
        {
            return RenderIsEntityFinalRender(entity) && (!CullsInteriors || RenderLodManager.EntityInFrustum(camera, entity));
        }

        private void AddSpecial(int key, SceneNode node)
        {
            if ((node.Archetype != null) && (Ask(node.Archetype) is { } renderable))
            {
                specials.Add((key, node, renderable));
            }
        }

        private void ForgetInteriors(WorldTree tree)
        {
            for (var i = interiors.Count - 1; i >= 0; i--)
            {
                if (interiors[i].Contents is not { } interior)
                {
                    interiors.RemoveAt(i);
                }
                else if (worldFrame - interior.LastFrame > IdleInteriorFrames)
                {
                    tree.Empty(interiors[i]);
                    interiors.RemoveAt(i);
                }
            }
        }

        // ---- models ----

        /// <summary>Looks up again what was edited, or all if a setting was changed.</summary>
        private void UpdateModels(GpuWorld world)
        {
            var edits = grmGeometryQB.ParameterUpdates;
            if (edits != meshSettings.Edits)
            {
                InitEditedGeometries();
            }
            var meshes = (renderproxies, shaders.BatchVersion, edits);
            if (meshes != meshSettings)
            {
                meshSettings = meshes;
                shaders.GpuScene!.UpdateAll();
            }
            var models = (waitforchildrentoload, renderhdtextures, gameFileCache.ProjectFilesVersion);
            if (models != modelSettings)
            {
                modelSettings = models;
                foreach (var archetype in world.GetArchetypes())
                {
                    if (archetype.Renderable != null)
                    {
                        world.Edited.Add(archetype);
                    }
                }
            }
            foreach (var archetype in world.Edited)
            {
                if (archetype.Slot >= 0)
                {
                    GetArchetypeRenderable(archetype.Archetype);
                }
            }
            world.Edited.Clear();
        }

        private void InitEditedGeometries()
        {
            foreach (var model in shaders.GpuScene!.Models)
            {
                foreach (var part in model.Renderable.AllModels)
                {
                    foreach (var geometry in part.Geometries)
                    {
                        if (geometry.DrawableGeom is { UpdateRenderableParameters: true } edited)
                        {
                            geometry.Init(edited);
                            edited.UpdateRenderableParameters = false;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Asks for the models that the GPU needs, or will need soon. Those that are not complete are asked for in each frame,
        /// so that what arrives shows at once, and the others often enough that nothing of them is unloaded.
        /// </summary>
        private void FindModels(GpuWorld world)
        {
            if (seenNeeds != world.NeedsVersion)
            {
                seenNeeds = world.NeedsVersion;
                GetArchetypes(world, world.Needed, neededArchetypes);
                GetArchetypes(world, world.Soon, soonArchetypes);
                foreach (var archetype in neededArchetypes)
                {
                    if (!archetype.IsSettled)
                    {
                        waitingArchetypes.Add(archetype);
                    }
                }
            }
            foreach (var archetype in world.Unsettled)
            {
                waitingArchetypes.Add(archetype);
            }
            world.Unsettled.Clear();
            waitingArchetypes.RemoveWhere(archetype => (archetype.Slot < 0) || !(IsNeeded(world, archetype) || (worldFrame - archetype.LastFrame <= AskedFrames)));
            foreach (var archetype in waitingArchetypes)
            {
                Find(archetype);
            }
            var cacheTime = Math.Min(renderableCache.CacheTime, gameFileCache.CacheTime);
            Rotate(neededArchetypes, ref neededCursor, cacheTime);
            Rotate(soonArchetypes, ref soonCursor, cacheTime);
            CheckWaiting(world);
        }

        private static bool IsNeeded(GpuWorld world, ArchetypeNode archetype)
        {
            return ((world.Needed[archetype.Slot >> 5] >> (archetype.Slot & 31)) & 1) != 0;
        }

        private static void GetArchetypes(GpuWorld world, ReadOnlySpan<uint> bits, List<ArchetypeNode> result)
        {
            result.Clear();
            for (var i = 0; i < bits.Length; i++)
            {
                for (var rest = bits[i]; rest != 0; rest &= rest - 1)
                {
                    if (world.GetArchetype((i * 32) + BitOperations.TrailingZeroCount(rest)) is { } archetype)
                    {
                        result.Add(archetype);
                    }
                }
            }
        }

        private void Rotate(List<ArchetypeNode> archetypes, ref int cursor, double cacheTime)
        {
            for (var i = PrefetchRequestCount(archetypes.Count, frameSeconds, cacheTime); i > 0; i--)
            {
                cursor %= archetypes.Count;
                var archetype = archetypes[cursor++];
                if (archetype.Slot >= 0)
                {
                    Find(archetype);
                }
            }
        }

        // For the entities that came or were changed just now, and whose model is not known: is that needed in this frame?
        private void CheckWaiting(GpuWorld world)
        {
            checkedGroups.Clear();
            foreach (var node in world.Waiting)
            {
                if ((node.Slot < 0) || (node.Archetype is not { Renderable: null } archetype))
                {
                    continue;
                }
                world.Touched++;
                if (node.Interior != null)
                {
                    if ((node.Interior.LastFrame == worldFrame) && IsShownInside(node.Entity))
                    {
                        Ask(archetype);
                    }
                    continue;
                }
                if (IsShown(node.Entity))
                {
                    Ask(archetype);
                }
                if (waitforchildrentoload)
                {
                    CheckGroup(world, node);
                    if (node.Parent != null)
                    {
                        CheckGroup(world, node.Parent);
                    }
                }
            }
            world.Waiting.Clear();
        }

        // If one of the children is shown, all are needed, and the parent as well until they are there.
        private void CheckGroup(GpuWorld world, SceneNode parent)
        {
            if ((parent.FirstChild == null) || !checkedGroups.Add(parent) || !LodManager.IsOpen(parent.Entity) || !LodManager.IsReached(parent.Entity))
            {
                return;
            }
            if (!IsPlaceTaken(world, parent))
            {
                return;
            }
            var missing = false;
            for (var child = parent.FirstChild; child != null; child = child.Next)
            {
                if (child.Archetype is { Renderable: null } archetype)
                {
                    missing |= Ask(archetype) == null;
                }
            }
            if (missing && (parent.Archetype != null))
            {
                Ask(parent.Archetype);
            }
        }

        private bool IsShown(YmapEntityDef entity)
        {
            return !LodManager.IsOpen(entity) && LodManager.IsReached(entity) && LodManager.IsInView(entity) && RenderIsEntityFinalRender(entity);
        }

        /// <summary>Whether one of the children is shown, if the parent is not.</summary>
        private bool IsPlaceTaken(GpuWorld world, SceneNode parent)
        {
            for (var child = parent.FirstChild; child != null; child = child.Next)
            {
                world.Touched++;
                if (TakesPlace(child.Entity) && !LodManager.IsOpen(child.Entity))
                {
                    return true;
                }
            }
            return false;
        }

        // ---- what lies under the mouse ----

        private readonly List<(int Key, RenderedDrawable Drawable)> drawables = new();

        /// <summary>
        /// Finds what is drawn in this frame, in the drawing order. While the GPU picks, <see cref="RenderedDrawables"/> only has
        /// what the CPU draws. The lock for rendering has to be held.
        /// </summary>
        /// <param name="result">Also has entities of other sources than the maps, at the end.</param>
        /// <param name="ray">Starts from the camera. Entities whose sphere it misses are left out if the GPU draws them.</param>
        internal void GetRenderedDrawables(List<RenderedDrawable> result, Ray? ray = null)
        {
            if (!PickedOnGpu || (world == null) || !RenderedDrawablesListEnable)
            {
                result.AddRange(RenderedDrawables);
                return;
            }
            drawables.Clear();
            foreach (var drawable in RenderedDrawables)
            {
                drawables.Add((world.Tree.Find(drawable.Entity) is { Page: not null } node ? GetDrawnKey(node) : GpuWorld.KeyAfter, drawable));
            }
            foreach (var page in world.FramePages)
            {
                if ((ray is { } line) && !IsHit(page, line))
                {
                    continue;
                }
                foreach (var node in page.Nodes)
                {
                    if ((node is { Special: false, Archetype.Renderable: { } renderable }) && ((ray == null) || IsHit(node, ray.Value)) && IsDrawnByGpu(world, node))
                    {
                        drawables.Add((GetDrawnKey(node), new RenderedDrawable { Drawable = renderable.Key, Archetype = node.Entity.Archetype, Entity = node.Entity }));
                    }
                }
            }
            foreach (var (_, drawable) in drawables.OrderBy(item => item.Key)) //keeps the order of what has the same key
            {
                result.Add(drawable);
            }
            drawables.Clear();
        }

        private bool IsDrawnByGpu(GpuWorld world, SceneNode node)
        {
            world.Touched++;
            var entity = node.Entity;
            if ((node.Archetype?.Renderable is not { IsLoaded: true }) || HideEntities.ContainsKey(entity.EntityHash))
            {
                return false;
            }
            if (node.Interior != null)
            {
                return (node.Interior.LastFrame == worldFrame) && IsShownInside(entity);
            }
            return IsShown(entity) || (waitforchildrentoload && StandsIn(world, node));
        }

        // An entity that is open is drawn with the first of its children that are shown.
        private int GetDrawnKey(SceneNode node)
        {
            if ((node.Interior == null) && LodManager.IsOpen(node.Entity))
            {
                for (var child = node.FirstChild; child != null; child = child.Next)
                {
                    if (TakesPlace(child.Entity) && !LodManager.IsOpen(child.Entity))
                    {
                        return GpuWorld.GetKey(child) + GpuWorld.KeyParent;
                    }
                }
            }
            return GpuWorld.GetKey(node);
        }

        // The sphere that WorldForm looks at first, with some room for rounding.
        private static bool GetSphere(SceneNode? node, out BoundingSphere sphere)
        {
            sphere = default;
            if (node?.Entity is not { Archetype: { } archetype } entity)
            {
                return false;
            }
            sphere.Center = entity.Position + entity.Orientation.Multiply(archetype.BSCenter);
            sphere.Radius = (archetype.BSRadius * 1.001f) + 0.01f;
            return true;
        }

        private bool IsHit(SceneNode node, Ray ray)
        {
            if (!GetSphere(node, out var sphere))
            {
                return false;
            }
            sphere.Center -= camera.Position;
            return ray.Intersects(ref sphere);
        }

        private bool IsHit(OrderPage page, Ray ray)
        {
            if (page.Bounds is not { } bounds)
            {
                bounds = new BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));
                foreach (var node in page.Nodes)
                {
                    if (GetSphere(node, out var sphere))
                    {
                        bounds.Minimum = Vector3.Min(bounds.Minimum, sphere.Center - sphere.Radius);
                        bounds.Maximum = Vector3.Max(bounds.Maximum, sphere.Center + sphere.Radius);
                    }
                }
                page.Bounds = bounds;
            }
            if (bounds.Minimum.X > bounds.Maximum.X)
            {
                return false;
            }
            bounds.Minimum -= camera.Position + new Vector3(0.1f);
            bounds.Maximum -= camera.Position - new Vector3(0.1f);
            return ray.Intersects(ref bounds);
        }

        // ---- what must not be unloaded ----

        private readonly List<GpuModel> textureUsers = new();

        private bool IsShownByGpu(RenderableTexture texture)
        {
            textureUsers.Clear();
            texture.GetUsers(textureUsers);
            foreach (var model in textureUsers)
            {
                if (IsShownByGpu(model.Renderable))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The GPU says only some frames later what it has drawn. Before something is unloaded, this looks at the entities
        /// themselves, as they are in the frame that was drawn just now.
        /// </summary>
        private bool IsShownByGpu(Renderable renderable)
        {
            if (!PickedOnGpu || (world == null) || (renderable.GpuModel is not { } model))
            {
                return false;
            }
            checkedGroups.Clear();
            foreach (var archetype in model.Archetypes)
            {
                foreach (var node in archetype.Users)
                {
                    if (node.Interior != null)
                    {
                        if ((node.Interior.LastFrame == worldFrame) && IsShownInside(node.Entity))
                        {
                            return true;
                        }
                    }
                    else if (IsShown(node.Entity) || (waitforchildrentoload && (IsWaitedFor(world, node.Parent) || StandsIn(world, node))))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // It is drawn for a child that is not loaded.
        private bool StandsIn(GpuWorld world, SceneNode node)
        {
            return IsMissingChild(node) && LodManager.IsOpen(node.Entity) && LodManager.IsReached(node.Entity) && IsPlaceTaken(world, node);
        }

        private static bool IsMissingChild(SceneNode parent)
        {
            for (var child = parent.FirstChild; child != null; child = child.Next)
            {
                if (child.Archetype is { Renderable: null })
                {
                    return true;
                }
            }
            return false;
        }

        // The children of an entity are needed together.
        private bool IsWaitedFor(GpuWorld world, SceneNode? parent)
        {
            return (parent != null) && checkedGroups.Add(parent) && LodManager.IsOpen(parent.Entity) && LodManager.IsReached(parent.Entity) && IsPlaceTaken(world, parent);
        }

        /// <summary>For what the CPU knows to be needed in this frame.</summary>
        private Renderable? Ask(ArchetypeNode archetype)
        {
            archetype.LastFrame = worldFrame;
            return Find(archetype);
        }

        private Renderable? Find(ArchetypeNode node)
        {
            var archetype = node.Archetype;
            var result = GetArchetypeRenderable(archetype);
            if ((result == null) && (node.Renderable is { } known) && IsReady(known))
            {
                // Its file was unloaded while nobody knew that it is in view. It comes back, and until then this looks the same.
                renderableCache.GetRenderable(known.Key);
                ArchetypeRenderables[archetype] = known;
                foundRenderables[archetype] = known;
                return known;
            }
            if (result != node.Renderable)
            {
                foundRenderables[archetype] = result; //it may have been looked up in this frame before the GPU knew of the archetype
            }
            return result;
        }

        private void AddFound(Archetype archetype, Renderable? renderable)
        {
            foundRenderables[archetype] = renderable;
        }

        /// <summary>
        /// Has to be called after models were looked up, and before they are drawn. Gives each new one its batches, in an order
        /// that does not depend on who picks what is drawn, and shows them to the GPU.
        /// </summary>
        private void AddBatches()
        {
            newRenderables.Clear();
            foreach (var (archetype, renderable) in foundRenderables)
            {
                if ((renderable != null) && (renderable.BatchVersion != shaders.BatchVersion))
                {
                    renderable.BatchVersion = shaders.BatchVersion;
                    newRenderables.Add((archetype.Hash, renderable));
                }
            }
            newRenderables.Sort((a, b) => a.Hash.CompareTo(b.Hash));
            foreach (var (_, renderable) in newRenderables)
            {
                shaders.AddBatches(renderable, renderproxies);
            }
            newRenderables.Clear();
            if ((world != null) && !geometryOnly)
            {
                try
                {
                    ShowToGpu(world);
                }
                catch (Exception ex) when (!preparing && (ex is not DeviceLostException))
                {
                    ForgetWorld();
                    shaders.StopGpuDriven(ex);
                }
            }
            foundRenderables.Clear();
        }

        private void ShowToGpu(GpuWorld world)
        {
            foreach (var (archetype, renderable) in foundRenderables)
            {
                if (world.Find(archetype) is not { } node)
                {
                    continue;
                }
                if (!preparing)
                {
                    node.LastFrame = worldFrame; //the CPU picks, and has asked for it
                }
                world.SetRenderable(node, renderable);
                node.IsSettled = IsSettled(archetype, renderable);
                if (node.IsSettled)
                {
                    waitingArchetypes.Remove(node);
                }
                else
                {
                    waitingArchetypes.Add(node);
                }
            }
        }

        /// <summary>Whether nothing would change if the model was looked up again.</summary>
        private bool IsSettled(Archetype archetype, Renderable? renderable)
        {
            if (renderable is not { AllTexturesLoaded: true })
            {
                return false;
            }
            if ((archetype.ClipDict != 0) && (renderable.ClipDict == null) && (gameFileCache.GetYcd(archetype.ClipDict) != null))
            {
                return false;
            }
            if (renderhdtextures && Array.Exists(renderable.HDtxds ?? [], txd => !txd.Loaded))
            {
                return false;
            }
            foreach (var model in renderable.AllModels)
            {
                if (!RenderIsModelFinalRender(model))
                {
                    continue;
                }
                foreach (var geometry in model.Geometries)
                {
                    if (Array.Exists(geometry.RenderableTextures, texture => texture is { IsLoaded: false }) || Array.Exists(geometry.RenderableTexturesHD, texture => texture is { IsLoaded: false }))
                    {
                        return false;
                    }
                }
            }
            return true;
        }
    }
}
