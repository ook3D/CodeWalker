using System.Reflection;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// The renderer of the world view with maps and models made for the test: it picks what is in the frame, and the
/// <see cref="WorldRig"/> draws it off screen.
/// </summary>
internal sealed class RendererRig : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly TestDevice test;

    public readonly WorldRig World;
    public readonly Renderer Renderer;
    public readonly GameFileCache Files = new(1024 * 1024, 10, "", false, "", false, "") { IsInited = true };
    public readonly Dictionary<MetaHash, YmapFile> Ymaps = [];
    public readonly List<Entity> Thrown = [];
    /// <summary>Called right before the world is picked, as a cutscene does that hands on its props and actors.</summary>
    public Action? BeforeWorld;

    public ShaderManager Shaders => World.Shaders;
    public Camera Camera => World.Camera;
    public RenderLodManager Lods => (RenderLodManager)typeof(Renderer).GetField("LodManager", Hidden)!.GetValue(Renderer)!;
    /// <summary>What the GPU picks from, or null if it does not.</summary>
    public GpuWorld? Choice => Shaders.GpuScene?.World;
    public RenderableCache Cache => (RenderableCache)typeof(Renderer).GetField("renderableCache", Hidden)!.GetValue(Renderer)!;

    /// <param name="picksOnCpu">The GPU only gets what was picked by the CPU.</param>
    public RendererRig(TestDevice test, bool gpuDriven, WorldRig? world = null, bool picksOnCpu = true)
    {
        this.test = test;
        World = world ?? new WorldRig(test, gpuDriven);
        Renderer = new Renderer(null!, Files) { shaders = World.Shaders, camera = World.Camera, renderhdtextures = false, PicksOnCpu = picksOnCpu };
        typeof(Renderer).GetProperty("context", Hidden)!.SetValue(Renderer, test.Context);
        Cache.OnDeviceCreated(test.Device);
    }

    /// <summary>What the caches would come up with for an archetype of this name.</summary>
    public Archetype AddModel(uint name, Renderable renderable, Archetype? archetype = null)
    {
        archetype ??= new Archetype();
        archetype.Hash = name;
        archetype._BaseArchetypeDef.name = archetype._BaseArchetypeDef.assetName = name;
        if (archetype.BSRadius == 0)
        {
            archetype.BSRadius = 2;
            archetype.BBMin = new Vector3(-1);
            archetype.BBMax = new Vector3(1);
        }
        var drawable = (gtaDrawable)renderable.Key;
        Files.AddProjectFile(new YdrFile(new RpfResourceFileEntry { Name = "", ShortNameHash = name }) { Drawable = drawable, Loaded = true });
        Remember(renderable);
        return archetype;
    }

    /// <summary>Puts a model that is loaded into the cache.</summary>
    public void Remember(Renderable renderable) => Remember("renderables", renderable.Key, renderable);

    public void Remember(RenderableTexture texture) => Remember("textures", texture.Key, texture);

    private void Remember<TKey, TItem>(string cache, TKey key, TItem item) where TKey : notnull
    {
        var lookup = typeof(RenderableCache).GetField(cache, Hidden)!.GetValue(Cache)!;
        ((Dictionary<TKey, TItem>)lookup.GetType().GetField("cacheitems", Hidden)!.GetValue(lookup)!)[key] = item;
        ((LinkedList<TItem>)lookup.GetType().GetField("loadeditems", Hidden)!.GetValue(lookup)!).AddLast(item);
    }

    /// <summary>Unloads all that nobody has used since the frame was begun, as if the cache time was over.</summary>
    public void EndFrame()
    {
        Cache.UnloadTime = -1;
        Cache.LastUpdate = DateTime.UtcNow;
        Cache.ContentThreadProc();
        for (var i = 0; i < 20; i++) // it stops after two milliseconds
        {
            Renderer.EndRender();
        }
    }

    /// <summary>A map whose entities have their places in it as their index. Parents are given with <see cref="YmapEntityDef.AddChildDirect"/>.</summary>
    public YmapFile AddMap(uint name, params YmapEntityDef[] entities)
    {
        var ymap = new YmapFile { _CMapData = new CMapData { name = name }, Loaded = true, HasChanged = true, AllEntities = entities, RootEntities = [.. entities.Where(entity => entity.Parent == null)] };
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i].Ymap = ymap;
            entities[i].Index = i;
        }
        Ymaps[name] = ymap;
        return ymap;
    }

    public static YmapEntityDef Place(Archetype? archetype, Vector3 position, float lodDist = 1000, float childLodDist = 0, uint children = 0, YmapEntityDef? parent = null, Vector3? scale = null)
    {
        var result = new YmapEntityDef
        {
            Scale = scale ?? Vector3.One,
            _CEntityDef = new CEntityDef { lodDist = lodDist, childLodDist = childLodDist, numChildren = children, archetypeName = archetype?.Hash ?? 0, position = position,
                parentIndex = -1, lodLevel = parent == null && children == 0 ? rage__eLodType.LODTYPES_DEPTH_ORPHANHD : children > 0 ? rage__eLodType.LODTYPES_DEPTH_LOD : rage__eLodType.LODTYPES_DEPTH_HD },
        };
        result.SetArchetype(archetype);
        result.SetPosition(position);
        result.LodDist = lodDist;
        result.ChildLodDist = childLodDist;
        parent?.AddChildDirect(result);
        return result;
    }

    /// <summary>Everything between the choice of what to draw and the drawing.</summary>
    public void Pick()
    {
        Shaders.BeginFrame(test.Context, World.Time, 1 / 60f);
        RenderWorld();
    }

    private void RenderWorld()
    {
        if (Shaders.GpuScene != null)
        {
            Shaders.GpuScene.RenderProxies = Renderer.renderproxies;
        }
        Renderer.RenderedDrawables.Clear(); // as in Renderer.BeginRender
        ((InteriorLighting)typeof(Renderer).GetField("interiorLighting", Hidden)!.GetValue(Renderer)!).Reset();
        BeforeWorld?.Invoke();
        Renderer.RenderWorld(Ymaps, Thrown);
    }

    /// <summary>A whole frame, off screen.</summary>
    public Picture Draw()
    {
        World.Draw(RenderWorld);
        var result = World.Read();
        World.Present();
        return result;
    }

    /// <summary>The same without waiting for the GPU.</summary>
    public void DrawOnly()
    {
        World.Draw(RenderWorld);
        World.Present();
    }

    /// <summary>All geometries of the frame that were handed on, whoever draws them.</summary>
    public IEnumerable<RenderableGeometryInst> Enqueued => World.Batches.SelectMany(batch => batch.Draws.Select(draw => Shaders.GpuScene!.GetGeometry(draw)).Concat(batch.Geometries));

    public void Dispose()
    {
        Cache.OnDeviceDestroyed();
        World.Dispose();
    }
}
