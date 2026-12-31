using System.Reflection;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>One of two equal worlds.</summary>
internal sealed class Twin(RendererRig rig)
{
    public readonly RendererRig Rig = rig;
    public Renderer Renderer => Rig.Renderer;
    public readonly List<Renderable> Models = [];
    public readonly List<Archetype> Archetypes = [];
    /// <summary>In both worlds the same entity has the same place in here.</summary>
    public readonly List<YmapEntityDef> Entities = [];
    public readonly List<YmapFile> Maps = [];

    public Archetype AddModel(Renderable renderable, Archetype? archetype = null)
    {
        Models.Add(renderable);
        archetype = Rig.AddModel((uint)(0x1000 + Archetypes.Count), renderable, archetype);
        Archetypes.Add(archetype);
        return archetype;
    }

    public YmapEntityDef Add(YmapEntityDef entity)
    {
        Entities.Add(entity);
        return entity;
    }

    public YmapFile AddMap(YmapFile? parent, params YmapEntityDef[] entities)
    {
        var map = Rig.AddMap((uint)(0x100 + Maps.Count), entities);
        map._CMapData.parent = parent?._CMapData.name ?? 0;
        map.Parent = parent;
        Maps.Add(map);
        return map;
    }
}

/// <summary>What was drawn of a batch, in the drawing order.</summary>
internal sealed record DrawnBatch(int Bucket, uint Shader, (int Entity, int Model, int Geometry)[] Meshes);

/// <summary>
/// Two worlds that are built and changed in the same way. In one the GPU picks what is drawn, in the other the CPU does and
/// draws it as well, without anything of the GPU scene.
/// </summary>
internal sealed class WorldTwins : IDisposable
{
    private static readonly MethodInfo Find = typeof(Renderer).GetMethod("GetArchetypeRenderable", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo AddBatches = typeof(Renderer).GetMethod("AddBatches", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly TestDevice test;

    public readonly Twin New;
    public readonly Twin Old;

    public WorldTwins(TestDevice test, bool shadows = true, bool deferred = true)
    {
        this.test = test;
        New = new Twin(new RendererRig(test, true, new WorldRig(test, true, shadows: shadows, deferred: deferred), false));
        Old = new Twin(new RendererRig(test, false, new WorldRig(test, false, shadows: shadows, deferred: deferred)));
    }

    public void Both(Action<Twin> action)
    {
        action(New);
        action(Old);
    }

    /// <summary>With the same numbers for both.</summary>
    public void Both(Random random, Action<Twin, Random> action)
    {
        var seed = random.Next();
        action(New, new Random(seed));
        action(Old, new Random(seed));
    }

    public void Look(Vector3 from, float yaw = 0, float pitch = 0)
    {
        Both(side =>
        {
            side.Rig.Camera.SetAuthoredPose(from, Quaternion.RotationAxis(Vector3.UnitX, -MathUtil.PiOverTwo + pitch) * Quaternion.RotationAxis(Vector3.UnitZ, yaw));
            side.Rig.Camera.Update(1 / 60f);
        });
    }

    /// <summary>Looks up all models, so that it does not matter who knew when that something is needed.</summary>
    public void FindAll()
    {
        Both(FindAll);
    }

    public static void FindAll(Twin side)
    {
        foreach (var archetype in side.Archetypes)
        {
            Find.Invoke(side.Renderer, [archetype]);
        }
        AddBatches.Invoke(side.Renderer, []);
    }

    /// <summary>The GPU also draws what is hidden behind other things, so that all it has picked can be compared.</summary>
    public bool DrawsHidden;
    /// <summary>Meshes that were left out because something is in front of them.</summary>
    public int Hidden;

    /// <summary>Draws a frame of both and compares what is in there.</summary>
    /// <returns>The meshes of each batch, with those that are hidden.</returns>
    /// <param name="ordered">The batches have to be in the same order, for which their models have to be known since the same frame.</param>
    public List<DrawnBatch> Compare(string what, bool pictures = true, bool ordered = true)
    {
        if (New.Rig.Choice is { } known)
        {
            known.DrawsHidden = DrawsHidden;
        }
        var picture = New.Rig.Draw();
        Assert.Empty(New.Rig.World.Failures);
        Assert.True(New.Renderer.PickedOnGpu, $"{what} The CPU has picked. The tree is irregular: {New.Rig.Choice?.Tree.IsIrregular}.");
        drawnByGpu = GetFromGpu();
        hidden = (int)test.Read<uint>(New.Rig.Choice!.Results!, 3)[2];
        CheckCounts(what);
        this.ordered = ordered;
        ComparePictures(what, picture, pictures);
        return drawnByCpu;
    }

    /// <summary>The same if the CPU has to pick in both.</summary>
    /// <param name="failures">What has failed so far.</param>
    public void CompareOnCpu(string what, int failures = 0, bool pictures = true)
    {
        var picture = New.Rig.Draw();
        Assert.Equal(failures, New.Rig.World.Failures.Count);
        Assert.False(New.Renderer.PickedOnGpu, what);
        ComparePictures(what, picture, pictures);
    }

    private bool ordered = true;

    private List<DrawnBatch> drawnByGpu = [];
    private List<DrawnBatch> drawnByCpu = [];
    private int hidden;

    /// <summary>What the CPU remembers about the pages and batches is what it would find if it looked again.</summary>
    private void CheckCounts(string what)
    {
        var resident = new Dictionary<ShaderBatch, int>();
        foreach (var archetype in New.Archetypes)
        {
            if (archetype.Observer is ArchetypeNode { Model: { } model } known)
            {
                Add(resident, model, known.Users.Count);
            }
        }
        foreach (var batch in New.Rig.World.Batches)
        {
            Assert.True(resident.GetValueOrDefault(batch) == batch.Resident, $"{what} {batch.Resident} resident meshes instead of {resident.GetValueOrDefault(batch)}.");
        }
        foreach (var page in New.Rig.Choice!.FramePages)
        {
            var nodes = page.Nodes.OfType<SceneNode>().ToArray();
            if (page.Parts != null)
            {
                var parts = new Dictionary<ShaderBatch, int>();
                foreach (var node in nodes.Concat(nodes.Where(node => node.Parent != null).Select(node => node.Parent!).Distinct()))
                {
                    if (node.Archetype?.Model is { } model)
                    {
                        Add(parts, model, 1);
                    }
                }
                Assert.True(parts.Count == page.Parts.Count && parts.All(part => page.Parts.GetValueOrDefault(part.Key) == part.Value), $"{what} The meshes of a page were not counted again.");
            }
            if (page.Bounds is { } bounds)
            {
                foreach (var entity in nodes.Select(node => node.Entity).Where(entity => entity.Archetype != null))
                {
                    var centre = entity.Position + entity.Orientation.Multiply(entity.Archetype!.BSCenter);
                    Assert.True(bounds.Contains(ref centre) == ContainmentType.Contains, $"{what} The bounds of a page were not found again.");
                }
            }
        }

        static void Add(Dictionary<ShaderBatch, int> counts, GpuModel model, int users)
        {
            foreach (var mesh in model.Parts)
            {
                counts[mesh.Batch!] = counts.GetValueOrDefault(mesh.Batch!) + users;
            }
        }
    }

    private void ComparePictures(string what, Picture picture, bool pictures)
    {
        var shadows = pictures && New.Rig.Shaders.shadows ? New.Rig.World.ReadShadows() : null;
        var expected = Old.Rig.Draw();
        if (New.Renderer.PickedOnGpu)
        {
            drawnByCpu = GetFromCpu();
            Assert.True(hidden == 0 || !New.Rig.Choice!.DrawsHidden, what);
            AssertSame(hidden == 0 ? Sort(drawnByCpu) : WithoutHidden(what), Sort(drawnByGpu), what);
            Hidden += hidden;
        }
        Assert.Equal(Old.Renderer.VisibleMlos.Select(mlo => Old.Entities.IndexOf(mlo)), New.Renderer.VisibleMlos.Select(mlo => New.Entities.IndexOf(mlo)));
        var lights = GetLights(Old);
        Assert.Equal(lights, GetLights(New));
        LightChanges += lights.Except(shownLights).Count();
        shownLights = lights;
        if (pictures)
        {
            GpuWorldTests.AssertEqual(test.Adapter, New.Rig.Shaders.deferred, expected, picture, what);
            if (shadows != null)
            {
                CompareShadows(shadows, Old.Rig.World.ReadShadows(), what);
            }
        }
    }

    /// <summary>What the CPU draws without the meshes that the GPU does not. There have to be as many of these as it says.</summary>
    private List<DrawnBatch> WithoutHidden(string what)
    {
        var drawn = drawnByGpu.ToDictionary(batch => (batch.Bucket, batch.Shader), batch => batch.Meshes.ToHashSet());
        var result = Sort(drawnByCpu).Select(batch => batch with { Meshes = [.. batch.Meshes.Where(mesh => drawn.GetValueOrDefault((batch.Bucket, batch.Shader))?.Contains(mesh) == true)] })
            .Where(batch => batch.Meshes.Length > 0).ToList();
        var missing = drawnByCpu.Sum(batch => batch.Meshes.Length) - result.Sum(batch => batch.Meshes.Length);
        Assert.True(missing == hidden, $"{what} {missing} meshes are missing, and {hidden} are said to be hidden.");
        return result;
    }

    private List<DrawnBatch> Sort(List<DrawnBatch> batches)
    {
        return ordered ? batches : [.. batches.OrderBy(batch => batch.Bucket).ThenBy(batch => batch.Shader)];
    }

    /// <summary>The GPU fits the depth of the cascades to the casters, and rounds that in another way.</summary>
    private void CompareShadows(float[] actual, float[] expected, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        var most = 0f;
        for (var i = 0; i < actual.Length; i++)
        {
            var difference = Math.Abs(actual[i] - expected[i]);
            most = Math.Max(most, difference);
        }
        ShadowDifference = Math.Max(ShadowDifference, most);
        Assert.True(most <= 1e-5f, $"{what} The shadow map is different by {most}, in {actual.Zip(expected).Count(pair => Math.Abs(pair.First - pair.Second) > 1e-5f)} places.");
    }
    public float ShadowDifference;

    /// <summary>How often a light came into view.</summary>
    public int LightChanges;
    private uint[] shownLights = [];

    private static uint[] GetLights(Twin side) => [.. side.Rig.Lods.VisibleLightsPrev.Select(light => light.Hash).Order()];

    public static void AssertSame(List<DrawnBatch> expected, List<DrawnBatch> actual, string what)
    {
        Assert.True(expected.Select(batch => (batch.Bucket, batch.Shader)).SequenceEqual(actual.Select(batch => (batch.Bucket, batch.Shader))),
            $"{what} Other batches: {string.Join(", ", expected.Select(batch => (batch.Bucket, batch.Shader)))} and {string.Join(", ", actual.Select(batch => (batch.Bucket, batch.Shader)))}");
        for (var i = 0; i < expected.Count; i++)
        {
            var (a, b) = (expected[i].Meshes, actual[i].Meshes);
            if (a.SequenceEqual(b))
            {
                continue;
            }
            var first = a.Zip(b).TakeWhile(pair => pair.First == pair.Second).Count();
            Assert.Fail($"{what} In bucket {expected[i].Bucket} shader {expected[i].Shader} there are {b.Length} meshes instead of {a.Length}, from {first} on: {string.Join(" ", b.Skip(first).Take(6))} instead of {string.Join(" ", a.Skip(first).Take(6))}. "
                + $"Missing: {string.Join(" ", a.Except(b).Take(6))}. Too much: {string.Join(" ", b.Except(a).Take(6))}.");
        }
    }

    /// <summary>What the CPU has enqueued.</summary>
    private List<DrawnBatch> GetFromCpu()
    {
        var (entities, geometries) = GetNames(Old);
        var result = new List<DrawnBatch>();
        foreach (var bucket in Old.Rig.Shaders.RenderBuckets)
        {
            foreach (var batch in bucket.Batches.Values.Where(batch => batch.Geometries.Count > 0))
            {
                Assert.Empty(batch.Draws);
                result.Add(new DrawnBatch(bucket.Index, batch.Key.ShaderFile, [.. batch.Geometries.Select(geometry => GetName(geometry, entities, geometries))]));
            }
        }
        return result;
    }

    /// <summary>The commands that the GPU has written, with what the CPU draws in between.</summary>
    private List<DrawnBatch> GetFromGpu()
    {
        var (entities, geometries) = GetNames(New);
        var scene = New.Rig.Shaders.GpuScene!;
        var world = scene.World!;
        var stride = IndirectCommands.MaterialDrawStride / 4;
        var counts = world.Lists.Count == 0 ? [] : test.Read<uint>(world.ListCounts!, world.Lists.Count);
        var commands = world.Commands == null ? [] : test.Read<uint>(world.Commands, world.Commands.Description.SizeInBytes / 4);
        var meshes = scene.Models.SelectMany(model => model.Meshes).Where(mesh => mesh != null).ToDictionary(mesh => mesh!.Slot, mesh => mesh!.Geometry);
        var size = System.Runtime.CompilerServices.Unsafe.SizeOf<MaterialConstants>();
        var materials = scene.MaterialConstants.Buffer.BufferCore.Address;
        var result = new List<DrawnBatch>();
        foreach (var bucket in New.Rig.Shaders.RenderBuckets)
        {
            foreach (var batch in bucket.Batches.Values)
            {
                var drawn = new List<(int, int, int)>();
                var next = 0;
                void AddGeometries(int end)
                {
                    for (; next < end; next++)
                    {
                        drawn.Add(GetName(batch.Geometries[next], entities, geometries));
                    }
                }
                foreach (var run in batch.Runs)
                {
                    AddGeometries(run.Before);
                    var list = world.Lists[run.First];
                    Assert.True(counts[run.First] <= list.Capacity && list.Capacity == run.Count, $"{counts[run.First]} draws in a list of {list.Capacity}.");
                    for (var i = 0; i < counts[run.First]; i++)
                    {
                        var command = commands.AsSpan((list.First + i) * stride, stride);
                        var address = command[32] | (ulong)command[33] << 32;
                        var entity = scene.Entities.Rows[(int)command[34]];
                        Assert.Equal(1u, command[39]);
                        drawn.Add((entities[entity.Position], geometries[meshes[(int)((address - materials) / (uint)size)]].Model, geometries[meshes[(int)((address - materials) / (uint)size)]].Geometry));
                    }
                }
                AddGeometries(batch.Geometries.Count);
                if (drawn.Count > 0)
                {
                    result.Add(new DrawnBatch(bucket.Index, batch.Key.ShaderFile, [.. drawn]));
                }
            }
        }
        return result;
    }

    private static (int, int, int) GetName(in RenderableGeometryInst geometry, Dictionary<Vector3, int> entities, Dictionary<RenderableGeometry, (int Model, int Geometry)> geometries)
    {
        var (model, index) = geometries[geometry.Geom];
        return (entities[geometry.Inst.Position], model, index);
    }

    private static (Dictionary<Vector3, int>, Dictionary<RenderableGeometry, (int Model, int Geometry)>) GetNames(Twin side)
    {
        var geometries = side.Models.SelectMany((model, i) => model.AllModels.SelectMany(part => part.Geometries).Select((geometry, j) => (geometry, (i, j)))).ToDictionary();
        return (side.Entities.Select((entity, i) => (entity.Position, i)).ToDictionary(), geometries);
    }

    public void Dispose()
    {
        New.Rig.Dispose();
        Old.Rig.Dispose();
    }
}
