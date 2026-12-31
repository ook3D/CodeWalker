using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>The GPU has to pick the same entities as RenderLodManager and Renderer.PickWorld, in the same order.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuChoiceTests(ITestOutputHelper output)
{
    internal static Vector3 NextPosition(Random random, float size, float height = 20)
    {
        return new Vector3(random.NextFloat(-size, size), random.NextFloat(-size, size), random.NextFloat(-height, height));
    }

    /// <summary>Models of all kinds, some of which only the CPU can draw.</summary>
    private static void AddModels(TestDevice test, Twin side, Random random, RenderableTexture?[] textures, int count = 16)
    {
        var passes = GpuWorldTests.GetPasses();
        for (var i = 0; i < count; i++)
        {
            var geometries = new List<RenderableGeometry>();
            for (var j = random.Next(1, 4); j > 0; j--)
            {
                geometries.AddRange(GpuWorldTests.CreateGeometries(test, random, textures, passes[random.Next(passes.Length)], 1));
            }
            if (i % 8 == 3)
            {
                geometries.Insert(random.Next(geometries.Count + 1), TestModels.Box(test.Device, shader: TestModels.Cable));
            }
            var model = TestModels.Create(test.Device, [.. geometries]);
            var archetype = new Archetype();
            if (i % 8 == 5)
            {
                CLightAttr[] lights = [new() { Falloff = 40, Direction = -Vector3.UnitZ, Tangent = Vector3.UnitX, Intensity = 1 }];
                ((gtaDrawable)model.Key).Lights = new atArray<CLightAttr> { data_items = lights };
                model.InitLights(lights);
            }
            else if (i % 8 == 6)
            {
                archetype = new TimeArchetype { ActiveHours = [.. Enumerable.Range(0, 24).Select(_ => random.Next(2) == 0)] };
            }
            else if (i % 8 == 7)
            {
                archetype._BaseArchetypeDef.flags = 2048; // only for shadows
            }
            side.AddModel(model, archetype);
        }
    }

    private static YmapEntityDef Create(Twin side, Random random, YmapEntityDef? parent, float size, int level)
    {
        var archetype = random.Next(25) == 0 ? null : side.Archetypes[random.Next(side.Archetypes.Count)];
        var position = parent == null ? NextPosition(random, size) : parent.Position + NextPosition(random, 30);
        var result = side.Add(RendererRig.Place(archetype, position, random.NextFloat(60, 200) * (1 + level * 2), random.NextFloat(40, 200) * level, 0, parent, new Vector3(new Vector2(random.NextFloat(1, 6)), random.NextFloat(1, 6))));
        result.SetOrientation(Quaternion.RotationAxis(Vector3.UnitZ, random.NextFloat(0, 6)));
        result._CEntityDef.lodLevel = level == 0 ? (parent == null ? rage__eLodType.LODTYPES_DEPTH_ORPHANHD : rage__eLodType.LODTYPES_DEPTH_HD) : (rage__eLodType)level;
        result._CEntityDef.tintValue = (uint)random.Next(4);
        result._CEntityDef.ambientOcclusionMultiplier = random.Next(256);
        return result;
    }

    /// <summary>Entities in up to four levels, with the children in other maps than the parents.</summary>
    private static void AddMaps(Twin side, Random random, int roots = 150, float size = 300)
    {
        var above = new List<YmapEntityDef>();
        for (var i = 0; i < roots; i++)
        {
            above.Add(Create(side, random, null, size, random.Next(4)));
        }
        var map = side.AddMap(null, [.. above]);
        while (above.Count > 0)
        {
            var below = new List<YmapEntityDef>();
            foreach (var parent in above)
            {
                var level = (int)parent._CEntityDef.lodLevel;
                if (level is 0 or > 3)
                {
                    continue;
                }
                var children = random.Next(5);
                for (var i = 0; i < children; i++)
                {
                    below.Add(Create(side, random, parent, size, level - 1));
                }
                // some do not come, and some maps have wrong numbers
                parent._CEntityDef.numChildren = random.Next(8) switch
                {
                    0 => 0,
                    1 => (uint)children + 1,
                    _ => (uint)children,
                };
            }
            if (below.Count == 0)
            {
                break;
            }
            random.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(below));
            map = side.AddMap(map, [.. below]);
            above = below;
        }
    }

    private static void AddInteriors(Twin side, Random random, int count = 4, float size = 200)
    {
        var parents = new List<YmapEntityDef>();
        var owners = new List<YmapEntityDef>();
        for (var i = 0; i < count; i++)
        {
            // some have a model for the distance, and beside them there is something without an inside
            var parent = i % 2 == 0 ? Create(side, random, null, size, 1) : null;
            var owner = side.Add(RendererRig.Place(null, parent?.Position + new Vector3(0, 0, 1) ?? NextPosition(random, size), 150, parent: parent));
            if (parent != null)
            {
                parents.Add(parent);
                parent.SetArchetype(side.Archetypes[i % 5]);
                parent._CEntityDef.numChildren = 1;
                if (i % 4 == 0)
                {
                    parent._CEntityDef.numChildren = 2;
                    owners.Add(Create(side, random, parent, size, 0));
                }
            }
            (owner.BBCenter, owner.BBExtent) = (owner.Position, new Vector3(20));
            (owner.BBMin, owner.BBMax) = (owner.BBCenter - owner.BBExtent, owner.BBCenter + owner.BBExtent);
            owner.Archetype = new MloArchetype();
            owner.IsMlo = true;
            owner.MloInstance = new MloInstanceData(owner, null);
            YmapEntityDef Inside()
            {
                var entity = Create(side, random, null, 0, 0);
                entity.MloParent = owner; // so that it moves with it
                entity.MloRefOrientation = entity.Orientation;
                entity.SetPosition(owner.Position + NextPosition(random, 20, 5));
                return entity;
            }
            owner.MloInstance.Entities = [.. Enumerable.Range(0, random.Next(30)).Select(_ => Inside())];
            owner.MloInstance.EntitySets = [.. Enumerable.Range(0, 3).Select(_ => new MloInstanceEntitySet(new MCMloEntitySet(), owner.MloInstance) { Visible = random.Next(2) == 0 })];
            foreach (var set in owner.MloInstance.EntitySets)
            {
                set.Entities.AddRange(Enumerable.Range(0, random.Next(6)).Select(_ => Inside()));
            }
            owners.Add(owner);
        }
        side.AddMap(side.AddMap(null, [.. parents]), [.. owners]);
    }

    internal static WorldTwins CreateWorld(TestDevice test, Random random, bool interiors = true, bool shadows = true, int models = 16)
    {
        var twins = new WorldTwins(test, shadows);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        twins.Both(random, (side, same) =>
        {
            AddModels(test, side, same, textures, models);
            AddMaps(side, same);
            if (interiors)
            {
                AddInteriors(side, same);
            }
        });
        return twins;
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void PicksTheSameFromAnywhere(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var meshes = 0;
        for (var seed = 1; seed <= 3; seed++)
        {
            var random = new Random(seed);
            using var twins = CreateWorld(test, random);
            twins.DrawsHidden = seed % 2 == 0;
            for (var i = 0; i < 25; i++)
            {
                twins.Look(NextPosition(random, 250), random.NextFloat(-3, 3), random.NextFloat(-0.4f, 0.4f));
                twins.FindAll();
                meshes += twins.Compare($"World {seed}, view {i}.", i % 5 == 0).Sum(batch => batch.Meshes.Length);
            }
            output.WriteLine($"Shadows differ by {twins.ShadowDifference}. {twins.Hidden} were hidden.");
        }
        output.WriteLine($"{meshes} meshes");
        Assert.True(meshes > 6000, $"{meshes}");
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatACutsceneHidesIsNotDrawn(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(8);
        using var twins = CreateWorld(test, random);
        twins.DrawsHidden = true; // or they could be missing for another reason
        var hidden = 0;
        for (var i = 0; i < 8; i++)
        {
            twins.Look(NextPosition(random, 200), random.NextFloat(-3, 3));
            twins.FindAll();
            int[] GetEntities(string what) => [.. twins.Compare($"View {i}, {what}.", false).SelectMany(batch => batch.Meshes).Select(mesh => mesh.Entity).Distinct().Order()];
            var all = GetEntities("everything");
            var some = all.Where((_, j) => j % 2 == 0).ToArray();
            twins.Both(side => side.Renderer.HideEntities = some.Select(j => side.Entities[j]).ToDictionary(entity => entity.EntityHash));
            Assert.Empty(GetEntities("without some").Intersect(some));
            twins.Both(side => side.Renderer.HideEntities.Clear());
            Assert.Equal(all, GetEntities("everything again"));
            hidden += some.Length;
        }
        Assert.True(hidden > 50, $"{hidden}");
    }

    private static T Pick<T>(Random random, IReadOnlyList<T> from) => from[random.Next(from.Count)];

    /// <summary>Settings of the view that decide what is shown.</summary>
    internal static void ChangeSettings(Twin side, Random random)
    {
        var renderer = side.Renderer;
        switch (random.Next(12))
        {
            case 0:
                renderer.renderworldMaxLOD = random.Next(2) == 0 ? rage__eLodType.LODTYPES_DEPTH_ORPHANHD : (rage__eLodType)random.Next(6);
                break;
            case 1:
                renderer.renderworldDetailDistMult = random.Next(2) == 0 ? 1 : random.NextFloat(0.2f, 3);
                break;
            case 2:
                renderer.timeofday = random.NextFloat(0, 24);
                break;
            case 3:
                renderer.renderproxies = !renderer.renderproxies;
                break;
            case 4:
                renderer.rendertimedents = random.Next(3) > 0;
                renderer.rendertimedentsalways = random.Next(3) == 0;
                break;
            case 5:
                renderer.waitforchildrentoload = random.Next(3) > 0;
                break;
            case 6:
                renderer.renderinteriors = random.Next(4) > 0;
                break;
            case 7:
                renderer.renderlights = random.Next(3) > 0;
                break;
            case 8:
                renderer.SelectedDrawable = random.Next(3) == 0 ? null : Pick(random, side.Models).Key;
                break;
            case 9:
                renderer.HideEntities.Clear();
                for (var i = random.Next(20); i > 0; i--)
                {
                    var hidden = Pick(random, side.Entities);
                    renderer.HideEntities[hidden.EntityHash] = hidden;
                }
                break;
            case 10:
                var map = !renderer.MapViewEnabled;
                renderer.MapViewEnabled = side.Rig.Camera.IsMapView = side.Rig.Camera.IsOrthographic = map;
                renderer.MapViewDetail = random.NextFloat(0.2f, 3);
                side.Rig.Camera.OrthographicSize = random.NextFloat(50, 600);
                break;
            default:
                side.Rig.Camera.IsOrthographic = random.Next(3) == 0 || renderer.MapViewEnabled;
                break;
        }
    }

    /// <summary>What an editor, a project or the streaming does to the world, and how they report it.</summary>
    internal static void Edit(Twin side, Random random)
    {
        var entity = Pick(random, side.Entities);
        switch (random.Next(14))
        {
            case 0:
                entity.SetPosition(entity.Position + NextPosition(random, 30));
                break;
            case 1:
                entity.SetScale(new Vector3(new Vector2(random.NextFloat(1, 9)), random.NextFloat(1, 6)));
                break;
            case 2 when !entity.IsMlo:
                entity.SetArchetype(random.Next(5) == 0 ? null : Pick(random, side.Archetypes));
                break;
            case 3:
                entity.LodDist = random.NextFloat(20, 700);
                entity.ChildLodDist = random.NextFloat(20, 500);
                entity.NotifyChanged();
                break;
            case 4:
                entity._CEntityDef.tintValue = (uint)random.Next(4);
                entity._CEntityDef.flags = random.Next(3) == 0 ? 536870912u : 0; // only for mirrors
                entity.NotifyChanged();
                break;
            case 5:
                var sets = side.Entities.Where(owner => owner.IsMlo).SelectMany(owner => owner.MloInstance!.EntitySets!).ToArray();
                if (sets.Length > 0)
                {
                    var set = Pick(random, sets);
                    set.Visible = !set.Visible;
                }
                break;
            case 6:
                if (Pick(random, side.Archetypes) is TimeArchetype timed)
                {
                    timed.ActiveHours = [.. Enumerable.Range(0, 24).Select(_ => random.Next(2) == 0)];
                }
                break;
            case 7:
                var archetype = Pick(random, side.Archetypes);
                archetype._BaseArchetypeDef.flags ^= 2048;
                archetype.NotifyChanged();
                break;
            case 8:
                Pick(random, side.Models).HasAnims ^= true;
                break;
            case 9:
                var geometry = Pick(random, Pick(random, side.Models).AllModels[0].Geometries);
                geometry.disableRendering = !geometry.disableRendering;
                geometry.Changed();
                break;
            case 10 or 11:
                var map = Pick(random, side.Maps);
                if (!side.Rig.Ymaps.Remove(map._CMapData.name))
                {
                    side.Rig.Ymaps.Add(map._CMapData.name, map);
                }
                break;
            case 12:
                map = Pick(random, side.Maps);
                map.LodManagerOldEntities ??= map.AllEntities;
                var added = Create(side, random, null, 300, random.Next(4));
                added.Ymap = map;
                map.AllEntities = [.. map.AllEntities!, added];
                map.LodManagerUpdate = true;
                break;
            case 13:
                // the model arrives, or another one that was not there
                var model = Pick(random, side.Models);
                model.IsLoaded = true;
                break;
        }
    }

    /// <summary>Nobody helps with the models here, as they are all known after the first frame.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, 0)]
    [AdapterData(TestAdapter.Nvidia, 2)]
    [AdapterData(TestAdapter.Amd, 0)]
    [AdapterData(TestAdapter.Amd, 2)]
    public void NothingIsDoubledOrMissingWhileTheCameraMoves(TestAdapter adapter, int delay)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(7);
        using var twins = CreateWorld(test, random);
        var position = Vector3.Zero;
        var yaw = 0f;
        var changes = 0;
        var before = new HashSet<(int, int, int)>();
        for (var i = 0; i < 160; i++)
        {
            position += new Vector3(random.NextFloat(-1, 3), random.NextFloat(0, 5), 0);
            yaw += random.NextFloat(-0.02f, 0.05f);
            if (i % 50 == 49)
            {
                position = NextPosition(random, 200);
            }
            twins.Look(position, yaw);
            if (i == 0)
            {
                twins.FindAll();
            }
            if (twins.New.Rig.Choice is { } world)
            {
                world.HoldsResults = delay > 0 && i % (delay + 1) != 0;
            }
            var meshes = twins.Compare($"Frame {i}.", i % 20 == 0).SelectMany(batch => batch.Meshes).ToHashSet();
            changes += meshes.Count(mesh => !before.Contains(mesh));
            before = meshes;
        }
        output.WriteLine($"{changes} meshes and {twins.LightChanges} lights came into view");
        Assert.True(changes > 500 && twins.LightChanges > 20, $"{changes}, {twins.LightChanges}");
    }

    /// <summary>What nobody could know of ahead shows some frames later, and nothing is wrong before that but what is missing.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void FindsWhatIsNeededAfterAJump(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        for (var seed = 1; seed <= 6; seed++)
        {
            var random = new Random(seed);
            using var twins = CreateWorld(test, random, shadows: false);
            for (var i = 0; i < 6; i++)
            {
                twins.Look(NextPosition(random, 200), random.NextFloat(-3, 3));
                for (var j = 0; j < 4; j++)
                {
                    twins.New.Rig.Draw();
                    twins.Old.Rig.Draw();
                }
                twins.Compare($"World {seed}, view {i}.", false, false);
            }
        }
    }

    public static TheoryData<int, int> Failures()
    {
        var result = new TheoryData<int, int>();
        foreach (var step in Enum.GetValues<WorldStep>())
        {
            foreach (var count in step == WorldStep.Draw ? new[] { 1, 2, 9, 17 } : [1])
            {
                result.Add((int)step, count);
            }
        }
        return result;
    }

    /// <summary>Nothing of the scene stays in memory for the rest of the session.</summary>
    private static void AssertNothingIsKept(Renderer renderer)
    {
        Type[] kept = [typeof(ArchetypeNode), typeof(SceneNode), typeof(GpuModel)];
        var fields = typeof(Renderer).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Where(field => field.FieldType.IsGenericType && field.FieldType.GetGenericArguments().SelectMany(type => type.GetGenericArguments().Prepend(type)).Any(kept.Contains)).ToArray();
        Assert.InRange(fields.Length, 7, 20);
        Assert.Empty(fields.Where(field => ((System.Collections.IEnumerable)field.GetValue(renderer)!).Cast<object>().Any()).Select(field => field.Name));
        Assert.Null(((RenderLodManager)typeof(Renderer).GetField("LodManager", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(renderer)!).Tree);
    }

    /// <summary>A model that cannot be shown to the GPU while the CPU picks. A fault made on purpose, so it stays away from real GPUs.</summary>
    [Fact]
    public void AFailureWhileTheCpuPicksKeepsNothing()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var twins = new WorldTwins(test);
        twins.Both(side =>
        {
            for (var i = 0; i < 4; i++)
            {
                side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)));
            }
            (side.Models[0].IsLoaded, side.Models[0].LoadQueued) = (false, true);
            side.AddMap(null, [.. Enumerable.Range(0, 4).Select(i => side.Add(RendererRig.Place(side.Archetypes[i], new Vector3(i * 4 - 6, 30, 0))))]);
        });
        twins.Look(Vector3.Zero);
        twins.New.Renderer.PicksOnCpu = true;
        twins.New.Rig.Shaders.BeginFrame(test.Context, 0, 0);
        var world = twins.New.Rig.Shaders.GpuScene!.CreateWorld();
        typeof(GpuWorld).GetField("partRanges", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(world, null);
        for (var i = 0; i < 3; i++)
        {
            twins.CompareOnCpu($"Frame {i}.", 1);
            AssertNothingIsKept(twins.New.Renderer);
        }
    }

    /// <summary>Two props that a cutscene hands on before the world is picked.</summary>
    private static void AddProps(TestDevice test, Twin side)
    {
        var archetype = side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device), TestModels.Box(test.Device)));
        var view = side.Rig.Camera.Position;
        var props = new[] { new Vector3(-6, 30, 3), new Vector3(7, 40, -2) }.Select(place => side.Add(RendererRig.Place(archetype, view + place, scale: new Vector3(3)))).ToArray();
        var drawable = side.Models[^1].Key;
        side.Rig.BeforeWorld = () =>
        {
            Assert.True(side.Renderer.RenderArchetype(archetype, props[0], null, false));
            Assert.True(side.Renderer.RenderDrawable(drawable, archetype, props[1]));
        };
    }

    private static void AddProps(TestDevice test, WorldTwins twins) => twins.Both(side => AddProps(test, side));

    /// <summary>Each prop casts its shadow once: either the CPU draws it, or the GPU does with what the CPU has picked.</summary>
    /// <param name="onCpu">How often the CPU has to draw each mesh.</param>
    private static void CheckProps(Twin side, int onCpu)
    {
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var casters = (List<RenderableGeometryInst>)typeof(ShaderManager).GetField("shadowcasters", Hidden)!.GetValue(side.Rig.Shaders)!;
        foreach (var prop in side.Entities.TakeLast(2))
        {
            Assert.Equal(2 * onCpu, casters.Count(caster => caster.Inst.Position == prop.Position));
            if (onCpu == 0)
            {
                Assert.True(side.Models[^1].GpuModel!.Instances.ContainsKey(prop));
            }
        }
    }

    /// <summary>
    /// What was handed on before the world casts its shadow, whoever picks the rest and also if that changes in the middle
    /// of the frame.
    /// </summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void PropsOfACutsceneCastTheirShadowsOnce(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var twins = CreateWorld(test, new Random(4));
        twins.Look(new Vector3(0, -150, 5));
        twins.FindAll();
        twins.Compare("Without props.");
        var without = twins.New.Rig.World.ReadShadows();
        AddProps(test, twins);
        for (var i = 0; i < 3; i++)
        {
            twins.Compare($"The GPU picks, {i}.");
            Assert.NotEqual(without, twins.New.Rig.World.ReadShadows());
            CheckProps(twins.New, 1);
        }
        // a mesh of the world goes away after it was picked, so the CPU has to start again
        for (var i = 0; i < 4; i++)
        {
            var changed = false;
            void Change(Twin side)
            {
                foreach (var geometry in side.Models.SkipLast(1).SelectMany(model => model.AllModels[0].Geometries.Take(1)))
                {
                    geometry.disableRendering = !geometry.disableRendering;
                    geometry.Changed();
                }
            }
            twins.New.Rig.World.Enqueued = () =>
            {
                Assert.True(twins.New.Renderer.PickedOnGpu);
                Change(twins.New);
                Change(twins.Old);
                changed = true;
            };
            twins.CompareOnCpu($"Picked again, {i}.");
            Assert.True(changed);
            twins.New.Rig.World.Enqueued = null;
            CheckProps(twins.New, 0);
            twins.Compare($"And the GPU, {i}.");
            CheckProps(twins.New, 1);
        }
        twins.New.Renderer.PicksOnCpu = true;
        twins.CompareOnCpu("The CPU picks.");
        CheckProps(twins.New, 0);
    }

    /// <summary>Of an interior in view of which nothing is shown, nothing is drawn, and not the first entity of all either.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AnEmptyInteriorDrawsNothing(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var twins = new WorldTwins(test);
        twins.Both(side =>
        {
            var archetype = side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)));
            side.AddMap(null, side.Add(RendererRig.Place(archetype, new Vector3(0, 30, 0)))); // takes the first row
            YmapEntityDef AddOwner(float x)
            {
                var owner = side.Add(RendererRig.Place(null, new Vector3(x, 40, 0)));
                (owner.BBCenter, owner.BBExtent) = (owner.Position, new Vector3(5));
                (owner.BBMin, owner.BBMax) = (owner.BBCenter - owner.BBExtent, owner.BBCenter + owner.BBExtent);
                owner.Archetype = new MloArchetype();
                owner.IsMlo = true;
                owner.MloInstance = new MloInstanceData(owner, null) { Entities = [] };
                return owner;
            }
            YmapEntityDef AddInside(YmapEntityDef owner, float z)
            {
                var entity = side.Add(RendererRig.Place(archetype, Vector3.Zero));
                entity.MloParent = owner;
                entity.MloRefOrientation = entity.Orientation;
                entity.SetPosition(owner.Position + new Vector3(0, 0, z));
                return entity;
            }
            var owners = new[] { AddOwner(-12), AddOwner(0), AddOwner(12) }; // the first is empty from the start
            owners[1].MloInstance!.AddEntity(AddInside(owners[1], 4));
            owners[1].MloInstance!.AddEntity(AddInside(owners[1], -4));
            var set = new MloInstanceEntitySet(new MCMloEntitySet(), owners[2].MloInstance!) { Visible = true };
            set.AddEntity(AddInside(owners[2], 4));
            owners[2].MloInstance!.EntitySets = [set];
            side.AddMap(null, owners);
        });
        twins.Look(Vector3.Zero);
        twins.FindAll();
        twins.DrawsHidden = true;
        void Check(string what, int expected)
        {
            for (var i = 0; i < 4; i++) // the GPU says later if it had no room
            {
                Assert.Equal(expected, twins.Compare($"{what}, {i}.").Sum(batch => batch.Meshes.Length));
                Assert.Equal(3, twins.New.Renderer.VisibleMlos.Count);
            }
        }
        Check("One is empty", 4);
        Assert.Equal(0, twins.New.Rig.Choice!.Tree.Find(twins.New.Entities[0])!.Slot);
        twins.Both(side => side.Entities[2].MloInstance!.DeleteEntity(side.Entities[2].MloInstance!.Entities[0]));
        Check("One was deleted", 3);
        twins.Both(side => side.Entities[2].MloInstance!.DeleteEntity(side.Entities[2].MloInstance!.Entities[0]));
        Check("The last one was deleted", 2);
        twins.Both(side => side.Entities[3].MloInstance!.EntitySets[0].Visible = false);
        Check("The set is off", 1);
        twins.Both(side => side.Entities[3].MloInstance!.EntitySets[0].Visible = true);
        Check("The set is on again", 2);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public void AFailureLeavesNoGapInTheFrame(int step, int count)
    {
        using var test = new TestDevice(TestAdapter.Warp);
        var random = new Random(11);
        using var twins = CreateWorld(test, random);
        twins.Look(new Vector3(0, -150, 5));
        AddProps(test, twins);
        twins.FindAll();
        for (var i = 0; i < 3; i++)
        {
            Assert.NotEmpty(twins.Compare($"Before, {i}."));
            CheckProps(twins.New, 1);
        }
        var left = count;
        twins.New.Rig.Choice!.AtStep = current =>
        {
            if ((int)current == step && --left == 0)
            {
                throw new InvalidOperationException("Made to fail.");
            }
        };
        for (var i = 0; i < 3; i++)
        {
            twins.CompareOnCpu($"Frame {i} from the failure on.", 1);
            Assert.Null(twins.New.Rig.Shaders.GpuScene);
            CheckProps(twins.New, 1);
            if (i > 0 || step == (int)WorldStep.Begin) // what fails later is found out in the next frame
            {
                AssertNothingIsKept(twins.New.Renderer);
            }
            twins.Look(new Vector3(i * 20, -120, 5), i * 0.3f);
        }
        Assert.Equal(["Made to fail."], twins.New.Rig.World.Failures);
        Assert.All(twins.New.Entities, entity => Assert.Null(entity.Observer));
        Assert.All(twins.New.Archetypes, archetype => Assert.Null(archetype.Observer));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void FollowsEveryChangeInTheSameFrame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var meshes = 0;
        for (var seed = 1; seed <= 4; seed++)
        {
            var random = new Random(seed * 100);
            using var twins = CreateWorld(test, random);
            twins.DrawsHidden = seed % 2 == 0;
            twins.Both(random, (side, same) =>
            {
                foreach (var model in side.Models.Where(_ => same.Next(4) == 0))
                {
                    (model.IsLoaded, model.LoadQueued) = (false, true);
                }
            });
            for (var i = 0; i < 80; i++)
            {
                if (i % 10 == 0)
                {
                    twins.Look(NextPosition(random, 200), random.NextFloat(-3, 3), random.NextFloat(-0.4f, 0.4f));
                    for (var j = random.Next(3); j > 0; j--)
                    {
                        twins.Both(random, ChangeSettings);
                    }
                    twins.Both(side => side.Rig.Camera.Update(1 / 60f));
                    twins.FindAll();
                }
                for (var j = random.Next(6); j > 0; j--)
                {
                    twins.Both(random, Edit);
                }
                meshes += twins.Compare($"World {seed}, frame {i}.", i % 20 == 0).Sum(batch => batch.Meshes.Length);
            }
        }
        output.WriteLine($"{meshes} meshes");
    }
}
