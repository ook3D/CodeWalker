using System.Reflection;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;
using Device = CodeWalker.Rendering.Direct3D12.Device;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Shadows with commands that the GPU writes, against the path that draws one caster after the other.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuSceneTests(ITestOutputHelper output)
{
    private static float Next(Random random, float from, float to) => from + random.NextSingle() * (to - from);

    private static Vector3 NextPosition(Random random, float range) => new(Next(random, -range, range), Next(random, -range, range), Next(random, -20, 20));

    private static void Turn(Random random, Placed placed)
    {
        placed.Orientation = Quaternion.RotationYawPitchRoll(Next(random, -3, 3), Next(random, -3, 3), Next(random, -3, 3));
        placed.Scale = new Vector3(new Vector2(Next(random, 0.5f, 6)), Next(random, 0.5f, 6));
        placed.Centre = new Vector3(Next(random, -1, 1), Next(random, -1, 1), Next(random, -1, 1));
        placed.Radius = 1.8f * Math.Max(placed.Scale.X, placed.Scale.Z) + 1;
    }

    private static Matrix NextTransform(Random random)
    {
        return Matrix.RotationZ(Next(random, -3, 3)) * Matrix.Translation(Next(random, -1, 1), Next(random, -1, 1), Next(random, -1, 1));
    }

    /// <summary>One model for each kind of vertices and material that the GPU draws, all with holes in their textures.</summary>
    private static List<Renderable> CreateModels(Device device, List<RenderableTexture> textures)
    {
        var random = new Random(5);
        (uint, byte)[] materials = [(0, 0), (TestModels.Cutout, 3), (TestModels.Trees, 3), (TestModels.Palette, 3), (TestModels.Trees, 0)];
        var result = new List<Renderable>();
        foreach (var (type, fields) in ShadowShader.StaticLayouts)
        {
            var geometries = new List<RenderableGeometry>();
            foreach (var (shader, bucket) in materials)
            {
                textures.Add(TestModels.Texture(device, textures.Count));
                geometries.Add(TestModels.Box(device, type, fields, shader, bucket, textures[^1], Next(random, 0.5f, 1)));
            }
            var model = TestModels.Create(device, [.. geometries.Skip(result.Count % 3).Take(1 + result.Count % 4)]);
            if (result.Count % 2 == 1)
            {
                model.HasTransforms = model.HDModels[0].UseTransform = true;
                model.HDModels[0].Transform = NextTransform(random);
            }
            result.Add(model);
        }
        return result;
    }

    private static void Free(IEnumerable<Renderable> models, IEnumerable<RenderableTexture> textures)
    {
        foreach (var model in models)
        {
            model.Unload();
        }
        foreach (var texture in textures)
        {
            texture.Unload();
        }
    }

    /// <summary>Both paths draw the same world, and the results have to be equal to the last bit.</summary>
    private void Compare(ShadowRig rig, ShadowRig old, IReadOnlyCollection<Placed> world, Vector4 wind = default)
    {
        old.Draw(world, wind);
        rig.Draw(world, wind);
        Assert.Null(old.Scene);
        AssertSame(old.ReadDepth(), rig.ReadDepth());
        if (rig.Scene != null)
        {
            var gpu = rig.CheckDraws(world);
            Assert.Equal(old.CpuCasters, rig.CpuCasters + gpu); // nothing twice
        }
        else
        {
            Assert.Equal(old.CpuCasters, rig.CpuCasters);
        }
    }

    private void AssertSame(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var covered = expected.Count(depth => depth < 1);
        var different = 0;
        var most = 0f;
        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                different++;
                most = Math.Max(most, Math.Abs(expected[i] - actual[i]));
            }
        }
        output.WriteLine($"{covered} texels in shadow, {different} different, by {most} at most");
        Assert.True(covered > 1000, "There is no shadow to compare.");
        Assert.True(different == 0, $"{different} of {covered} texels are different, by {most} at most.");
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void EachCascadeGetsTheCastersThatTheCpuWouldPick(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        var random = new Random(1);
        var models = Enumerable.Range(0, 40).Select(_ => TestModels.Create(test.Device, [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => TestModels.Box(test.Device))])).ToList();
        var world = new List<Placed>();
        for (var i = 0; i < 6000; i++)
        {
            var placed = new Placed(models[random.Next(models.Count)], NextPosition(random, MathF.Pow(10, Next(random, 0.5f, 3.6f))));
            Turn(random, placed);
            placed.Radius = MathF.Pow(10, Next(random, -2, 2));
            world.Add(placed);
        }
        foreach (var camera in new[] { Vector3.Zero, new Vector3(333.3f, -1234.5f, 21.7f), new Vector3(-701.123f, 400.9f, 30) })
        {
            rig.Look(camera);
            rig.Draw(world);
            var draws = rig.ReadDraws();
            output.WriteLine(string.Join(", ", draws.Select(list => list.Count)));
            Assert.InRange(rig.CheckDraws(world), 1000, 40000);
            Assert.Equal(0, rig.CpuCasters);
            Assert.All(draws, list => Assert.InRange(list.Count, 1, rig.Scene!.Items.Used - 1));
        }
        Assert.Empty(rig.Failures);
        Free(models, []);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheShadowsAreTheSameAsBefore(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        using var old = new ShadowRig(test, false);
        var textures = new List<RenderableTexture>();
        var models = CreateModels(test.Device, textures);
        var random = new Random(2);
        var world = new List<Placed>();
        foreach (var model in models.Concat(models).Concat(models))
        {
            var placed = new Placed(model, NextPosition(random, 25));
            Turn(random, placed);
            world.Add(placed);
        }
        Compare(rig, old, world);
        Assert.Equal(0, rig.CpuCasters);
        rig.Present();
        var wind = new Vector4(0.7f, 0.2f, 0.4f, 1.3f);
        foreach (var camera in new[] { new Vector3(3, -8, 5), new Vector3(431.7f, 17.3f, 30.1f) })
        {
            foreach (var placed in world)
            {
                placed.Position += camera;
            }
            rig.Look(camera);
            old.Look(camera);
            Compare(rig, old, world, wind);
            rig.Present();
        }
        Assert.Empty(rig.Failures);
        Free(models, textures);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void SpecialMeshesAreDrawnOnceAndByTheOldPath(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        using var old = new ShadowRig(test, false);
        using var texture = new Unloader(TestModels.Texture(test.Device, 1));
        RenderableGeometry Box(uint shader = 0, VertexType type = VertexType.Default, byte bucket = 0) => TestModels.Box(test.Device, type, shader: shader, bucket: bucket, texture: texture.Texture);

        var random = new Random(4);
        var models = new Dictionary<string, Renderable>
        {
            ["plain"] = TestModels.Create(test.Device, Box(), Box(TestModels.Cutout, bucket: 3)),
            ["skinned"] = TestModels.Create(test.Device, Box(type: VertexType.PBBNCT), Box()),
            ["hair"] = TestModels.Create(test.Device, Box(TestModels.Hair)),
            ["cable"] = TestModels.Create(test.Device, Box(TestModels.Cable)),
            ["animated"] = TestModels.Create(test.Device, Box()),
            ["vertices without a shadow"] = TestModels.Create(test.Device, Box(type: VertexType.PCT)),
            ["decal"] = TestModels.Create(test.Device, Box(TestModels.Decal, bucket: 2)),
            ["cloth"] = TestModels.Create(test.Device, Box()),
        };
        models["animated"].HasAnims = true;
        models["cloth"].Cloth = (ClothInstance)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ClothInstance));
        var world = new List<Placed>();
        foreach (var model in models.Values)
        {
            for (var i = 0; i < 3; i++)
            {
                var placed = new Placed(model, NextPosition(random, 12));
                Turn(random, placed);
                world.Add(placed);
            }
        }
        world.Add(new Placed(models["plain"], new Vector3(4, 4, 4)) { Entity = null });
        world.Add(new Placed(models["plain"], new Vector3(-4, 4, 4)) { Entity = world[0].Entity }); // drawn a second time, somewhere else

        Compare(rig, old, world);
        bool[] OnGpu(string name) => [.. models[name].HDModels[0].Geometries.Select(geometry => geometry.OnGpu)];
        Assert.Equal([true, true], OnGpu("plain"));
        Assert.Equal([false, true], OnGpu("skinned"));
        foreach (var name in new[] { "hair", "cable", "animated", "vertices without a shadow", "decal", "cloth" })
        {
            Assert.Equal([false], OnGpu(name));
        }
        Assert.InRange(rig.CpuCasters, 1, old.CpuCasters - 1);

        // an animation ends, and another starts
        models["animated"].HasAnims = false;
        models["plain"].HasAnims = true;
        Compare(rig, old, world);
        Assert.Equal([true], OnGpu("animated"));
        Assert.Equal([false, false], OnGpu("plain"));
        models["plain"].HasAnims = false;
        Compare(rig, old, world);
        Assert.Equal([true, true], OnGpu("plain"));
        Assert.Empty(rig.Failures);
        Free(models.Values, []);
    }

    private sealed class Unloader(RenderableTexture texture) : IDisposable
    {
        public RenderableTexture Texture => texture;
        public void Dispose() => texture.Unload();
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void EditedAndReloadedModelsShowInTheSameFrame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        using var old = new ShadowRig(test, false);
        var textures = Enumerable.Range(0, 4).Select(seed => TestModels.Texture(test.Device, seed)).ToList();
        var changing = TestModels.Box(test.Device, shader: TestModels.Cutout, bucket: 3, texture: textures[0]);
        var other = TestModels.Box(test.Device, shader: TestModels.Cutout, bucket: 3, texture: textures[1], size: 0.7f);
        var model = TestModels.Create(test.Device, changing, other);
        var world = Enumerable.Range(0, 9).Select(i => new Placed(model, new Vector3(i % 3 * 4 - 4, i / 3 * 4 - 4, 0))).ToList();
        var pictures = new List<float[]>();
        void Check(int slots, bool changed = true)
        {
            Compare(rig, old, world);
            var picture = rig.ReadDepth();
            Assert.Equal(changed, pictures.Count == 0 || !picture.AsSpan().SequenceEqual(pictures[^1]));
            pictures.Add(picture);
            Assert.Equal(slots, rig.Scene!.TextureCount);
            Assert.Equal(slots, test.Context.Textures.Used);
            rig.CheckTables();
            rig.Present();
        }

        Check(2);
        TestModels.SetTexture(changing, textures[2]);
        Check(2);
        textures[2].Unload(); // as the cache does it when the texture was not used for a while
        Check(1);
        TestModels.SetTexture(changing, textures[1]);
        Check(1);
        changing.RenderableTexturesHD[0] = textures[3];
        Check(2);
        changing.HardAlphaBlend = 0.8f;
        changing.Changed();
        Check(2);
        changing.DrawableGeom!.Shader!.DrawBucket = 0; // opaque
        Check(2);
        (changing.DrawableGeom.Shader.FileName, changing.DrawableGeom.Shader.DrawBucket) = (TestModels.Decal, 2);
        Check(2); // the world view still needs its texture
        Assert.False(changing.OnGpu);
        (changing.DrawableGeom.Shader.FileName, changing.DrawableGeom.Shader.DrawBucket) = (TestModels.Cutout, 0);
        Check(2);
        changing.disableRendering = true;
        rig.Draw(world);
        Assert.False(changing.OnGpu);
        changing.disableRendering = false;
        Check(2, false);
        model.HasTransforms = model.HDModels[0].UseTransform = true;
        model.HDModels[0].Transform = Matrix.Translation(0.3f, 0, 1.5f);
        Check(2);
        world[4].Position += 1;
        world[5].Scale *= 1.5f;
        Check(2);
        world.RemoveRange(0, 3); // deleted entities
        Check(2);
        var added = TestModels.Box(test.Device, size: 1.2f);
        added.Owner = model.HDModels[0];
        model.HDModels[0].Geometries = [added, other]; // a geometry from the editor instead of the first
        Check(1);
        model.Unload();
        Assert.Equal(0, rig.Scene!.ModelCount);
        model = TestModels.Create(test.Device, TestModels.Box(test.Device, size: 1.3f));
        world.ForEach(placed => placed.Renderable = model);
        Check(0);
        Assert.Empty(rig.Failures);
        Free([model], textures);
        changing.Unload();
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheTablesStayRightThroughRandomChanges(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true, 16);
        var random = new Random(6);
        var textures = Enumerable.Range(0, 20).Select(seed => TestModels.Texture(test.Device, seed)).ToList();
        Renderable NextModel() => TestModels.Create(test.Device, [.. Enumerable.Range(0, random.Next(1, 5)).Select(_ =>
            TestModels.Box(test.Device, random.Next(2) == 0 ? VertexType.Default : VertexType.PNCCT, shader: TestModels.Cutout, bucket: 3, texture: textures[random.Next(20)]))]);
        var models = Enumerable.Range(0, 12).Select(_ => NextModel()).ToList();
        var world = new List<Placed>();
        var hidden = new List<Placed>();
        var checks = 0;
        for (var frame = 0; frame < 400; frame++)
        {
            for (var i = random.Next(20); i > 0; i--)
            {
                switch (random.Next(8))
                {
                    case 0 or 1 or 2: // streamed in
                        world.Add(new Placed(models[random.Next(models.Count)], NextPosition(random, 100)) { Radius = Next(random, 1, 5), Entity = random.Next(4) == 0 ? null : new YmapEntityDef() });
                        break;
                    case 3 when world.Count > 0: // moved
                        world[random.Next(world.Count)].Position = NextPosition(random, 100);
                        break;
                    case 4 when world.Count > 0: // out of view
                        hidden.Add(world[random.Next(world.Count)]);
                        world.Remove(hidden[^1]);
                        break;
                    case 5 when hidden.Count > 0: // back again
                        world.Add(hidden[random.Next(hidden.Count)]);
                        hidden.Remove(world[^1]);
                        break;
                    case 6 when world.Count > 0: // deleted
                        world.RemoveAt(random.Next(world.Count));
                        break;
                    case 7 when random.Next(6) == 0: // unloaded and loaded again
                        var index = random.Next(models.Count);
                        var gone = models[index];
                        gone.Unload();
                        models[index] = NextModel();
                        foreach (var placed in world.Concat(hidden).Where(placed => placed.Renderable == gone))
                        {
                            placed.Renderable = models[index];
                        }
                        break;
                }
            }
            rig.Draw(world);
            Assert.Empty(rig.Failures);
            if ((frame % 16 == 15 || frame < 3) && rig.Scene!.Items.Used > 0)
            {
                rig.CheckTables();
                checks += rig.CheckDraws(world);
            }
            rig.Present();
        }
        var scene = rig.Scene!;
        output.WriteLine($"{checks} draws checked, {world.Count} entities, tables of {scene.Entities.Capacity}, {scene.Items.Capacity} and {scene.Meshes.Capacity} rows");
        Assert.True(checks > 5000);
        Assert.True(scene.Entities.Capacity > 16 && scene.Meshes.Capacity > 16 && scene.Items.Capacity > 32);
        Assert.Equal(textures.Count(texture => models.Any(model => model.GpuModel != null && model.HDModels[0].Geometries.Any(geometry => geometry.RenderableTextures[0] == texture))), scene.TextureCount);
        Free(models, []);
        AssertEmpty(test, rig);
        Free([], textures);
    }

    private static void AssertEmpty(TestDevice test, ShadowRig rig)
    {
        var scene = rig.Scene!;
        Assert.Equal((0, 0, 0), (scene.ModelCount, scene.InstanceCount, scene.TextureCount));
        Assert.Equal((0, 0, 0, 0), (scene.Entities.Used, scene.Items.Used, scene.Meshes.Used, scene.Materials.Used));
        Assert.Equal(0, test.Context.Textures.Used);
        Assert.All(scene.Items.Rows.ToArray(), item => Assert.Equal(ItemRow.None, item.Mesh));
        Assert.All(scene.Meshes.Rows.ToArray(), mesh => Assert.Equal(0ul, mesh.VertexAddress));
    }

    [Fact]
    public void TheConstantsMayLieAtTheEndOfTheirMemory()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var rig = new ShadowRig(test, true);
        var random = new Random(9);
        var model = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var world = Enumerable.Range(0, 500).Select(_ => new Placed(model, NextPosition(random, 300))).ToList();
        for (var i = 0; i < 40; i++)
        {
            test.Context.AllocateConstants((2 << 20) + (i % 7 + 1 << 16) - 2048, out _); // a page of its own but for the end
            var picked = world.Where(_ => random.Next(3) > 0).ToList(); // threads end at different times
            rig.Draw(picked);
            rig.CheckDraws(picked);
            rig.Present();
        }
        Assert.Empty(rig.Failures);
        model.Unload();
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AMeshAndItsMaterialShareARow(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true, 16);
        var scene = rig.Scene!;
        Assert.Same(scene.Meshes.Slots, scene.Materials.Slots);
        scene.Meshes.Remove(scene.Meshes.Add(default), default);
        // The GPU may finish at any time, also between the two halves of a new row.
        for (var i = 0; i < 40; i++)
        {
            var slot = scene.Meshes.Add(new MeshRow { IndexCount = (uint)i + 1 });
            test.Finish();
            scene.Materials.Place(slot, new MaterialRow { Texture = (uint)i + 1 });
        }
        Assert.Equal(scene.Meshes.Count, scene.Materials.Count);
        Assert.All(Enumerable.Range(0, scene.Meshes.Count), slot => Assert.Equal(scene.Meshes.Rows[slot].IndexCount, scene.Materials.Rows[slot].Texture));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AnUnloadedModelLeavesNothingBehind_AndItsRowsRestUntilTheGpuIsDone(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        using var texture = new Unloader(TestModels.Texture(test.Device, 1));
        var first = TestModels.Create(test.Device, TestModels.Box(test.Device, texture: texture.Texture));
        var second = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var third = TestModels.Create(test.Device, TestModels.Box(test.Device));
        test.Finish();
        rig.Draw([new Placed(first, Vector3.Zero)]);
        first.Unload();
        Assert.Null(first.GpuModel);
        AssertEmpty(test, rig);

        rig.Draw([new Placed(second, Vector3.Zero)]); // the commands of the first draw have not even started
        Assert.Equal(2, rig.Scene!.Meshes.Count);
        Assert.Equal(1, second.GpuModel!.Meshes[0]!.Slot);
        Assert.Equal(1, second.GpuModel.Instances.Values.Single().Slot);
        rig.CheckTables(); // waits for the GPU
        rig.Draw([new Placed(third, Vector3.Zero)]);
        Assert.Equal(0, third.GpuModel!.Meshes[0]!.Slot);
        Assert.Equal(0, third.GpuModel.Instances.Values.Single().Slot);
        rig.CheckTables();
        rig.Scene.Release(third.GpuModel); // twice does no harm
        third.Unload();
        second.Unload();
        AssertEmpty(test, rig);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void EntitiesThatAreNotPickedAnyMoreAreForgotten(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        var stays = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var goes = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var world = Enumerable.Range(0, 1000).Select(i => new Placed(i % 2 == 0 ? stays : goes, new Vector3(i % 40, i / 40, 0))).ToList();
        rig.Draw(world);
        Assert.Equal((2, 1000), (rig.Scene!.ModelCount, rig.Scene.InstanceCount));
        var left = world.Where((placed, i) => i % 4 == 0).ToList(); // as if a ymap was unloaded
        for (var i = 0; i < GpuScene.IdleFrames; i++)
        {
            rig.Begin(left);
        }
        Assert.Equal(1000, rig.Scene.InstanceCount);
        for (var i = 0; i < 10; i++)
        {
            rig.Begin(left);
        }
        Assert.Equal((1, 250, 250, 250), (rig.Scene.ModelCount, rig.Scene.InstanceCount, rig.Scene.Entities.Used, rig.Scene.Items.Used));
        Assert.Null(goes.GpuModel);
        rig.Draw(world);
        rig.CheckTables();
        rig.CheckDraws(world);
        Free([stays, goes], []);
        AssertEmpty(test, rig);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ThousandsOfMeshesFitAndTexturesOutliveTheDescriptorHeap(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter, 256);
        using var rig = new ShadowRig(test, true, 16);
        using var old = new ShadowRig(test, false);
        var textures = Enumerable.Range(0, 300).Select(seed => TestModels.Texture(test.Device, seed)).ToList();
        var models = Enumerable.Range(0, 700).Select(i => TestModels.Create(test.Device, [.. Enumerable.Range(0, 5).Select(j =>
            TestModels.Box(test.Device, shader: TestModels.Cutout, bucket: 3, texture: textures[(i + j) % 300], size: 1 + j * 0.2f))])).ToList();
        var random = new Random(8);
        var world = models.Select(model => new Placed(model, NextPosition(random, 60))).ToList();
        var ring = (DescriptorRing)typeof(DeviceContext).GetField("descriptors", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(test.Context)!;
        rig.Draw(world.Take(50));
        var size = ring.Size;
        textures[299].Unload(); // its descriptor stays in the copies
        Compare(rig, old, world); // the old path fills the ring
        output.WriteLine($"{size} descriptors before, {ring.Size} after, {rig.Scene!.Meshes.Used} meshes");
        Assert.True(ring.Size > size);
        Assert.Equal(3500, rig.Scene.Meshes.Used);
        Assert.Equal(299, rig.Scene.TextureCount);
        Compare(rig, old, world);
        Free(models, textures);
        AssertEmpty(test, rig);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TwoWorldsShareADevice(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var old = new ShadowRig(test, false);
        var first = new ShadowRig(test, true);
        using var second = new ShadowRig(test, true);
        var worlds = new List<Placed>[2];
        var textures = new List<RenderableTexture>();
        var models = new List<Renderable>[2];
        var random = new Random(9);
        for (var i = 0; i < 2; i++) // each window loads for itself
        {
            models[i] = CreateModels(test.Device, textures);
            worlds[i] = [.. models[i].Select(model => new Placed(model, NextPosition(random, 20)))];
        }
        for (var frame = 0; frame < 3; frame++)
        {
            Compare(first, old, worlds[0]);
            Compare(second, old, worlds[1]);
            second.Present();
        }
        Assert.NotSame(first.Scene, second.Scene);
        Assert.Equal(first.Scene!.TextureCount + second.Scene!.TextureCount, test.Context.Textures.Used);
        first.Dispose(); // one window closes
        Assert.Equal(second.Scene.TextureCount, test.Context.Textures.Used);
        Free(models[0], []);
        for (var frame = 0; frame < 3; frame++)
        {
            Compare(second, old, worlds[1]);
            second.Present();
        }
        Free(models[1], textures);
        AssertEmpty(test, second);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ASceneCanGoWhileItsFramesAreStillDrawn(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        for (var round = 0; round < 6; round++)
        {
            var textures = new List<RenderableTexture>();
            var rig = new ShadowRig(test, true, 16);
            var models = CreateModels(test.Device, textures);
            var world = models.Select((model, i) => new Placed(model, new Vector3(i * 3, 0, 0))).ToList();
            for (var frame = 0; frame < 3; frame++)
            {
                rig.Draw(world);
                if (frame < 2 || round % 2 == 0)
                {
                    test.Context.Submit(); // and does not wait
                }
            }
            if (round < 3)
            {
                rig.Dispose();
                Free(models, textures);
            }
            else
            {
                Free(models, textures); // the other way round
                rig.Dispose();
            }
            Assert.Empty(rig.Failures);
        }
        Assert.Equal(0, test.Context.Textures.Used);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WithoutTheGpuPathNoShadowIsMissing(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var old = new ShadowRig(test, false);
        var textures = new List<RenderableTexture>();
        var models = CreateModels(test.Device, textures);
        var random = new Random(10);
        var world = models.Select(model => new Placed(model, NextPosition(random, 15))).ToList();

        var tier = test.Device.BindingTier;
        test.Device.BindingTier = D12.ResourceBindingTier.Tier1;
        using (var rig = new ShadowRig(test, true))
        {
            Compare(rig, old, world);
            Compare(rig, old, world);
            Assert.Null(rig.Scene);
            Assert.Contains("tier 1", Assert.Single(rig.Failures));
        }
        test.Device.BindingTier = tier;

        // in the middle of recording: before the first command, and after both dispatches
        foreach (var name in new[] { "counts", "groupCounts" })
        {
            using var rig = new ShadowRig(test, true);
            Compare(rig, old, world);
            Assert.NotNull(rig.Scene);
            var scene = rig.Scene;
            ((Buffer)typeof(GpuScene).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!).Dispose();
            Compare(rig, old, world);
            Assert.Null(rig.Scene);
            Assert.Single(rig.Failures);
            Compare(rig, old, world);
            Assert.Single(rig.Failures); // off for good
            Assert.All(models, model => Assert.Null(model.GpuModel));
            Assert.Equal(0, test.Context.Textures.Used);
        }

        using (var rig = new ShadowRig(test, true)) // a list on the GPU that is too short
        {
            rig.Draw(world);
            var mesh = models[0].GpuModel!.Meshes.First(found => found != null)!;
            mesh.Row.Capacity = 0;
            mesh.Geometry.Changed();
            rig.Draw(world);
            test.Finish();
            Compare(rig, old, world);
            Assert.Null(rig.Scene);
            Assert.Contains("had no room", Assert.Single(rig.Failures));
        }
        Free(models, textures);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ALostDeviceIsNotMistakenForAFailure(TestAdapter adapter)
    {
        using (var test = new TestDevice(adapter) { ExpectMessages = true })
        {
            using var rig = new ShadowRig(test, true);
            var model = TestModels.Create(test.Device, TestModels.Box(test.Device));
            var world = new List<Placed> { new(model, Vector3.Zero) };
            rig.Draw(world);
            using var expected = HardwareGuard.ExpectLoss();
            using (var native = test.Device.Native.QueryInterface<D12.ID3D12Device5>())
            {
                native.RemoveDevice();
            }
            Assert.Throws<DeviceLostException>(() =>
            {
                for (var i = 0; i < 3; i++)
                {
                    rig.Draw(world);
                    rig.Present();
                }
            });
            Assert.Empty(rig.Failures);
            model.Unload();
        }
        using var next = new TestDevice(adapter);
        using var again = new ShadowRig(next, true);
        using var old = new ShadowRig(next, false);
        var reloaded = TestModels.Create(next.Device, TestModels.Box(next.Device));
        Compare(again, old, [new Placed(reloaded, Vector3.Zero)]);
        reloaded.Unload();
    }

    [Fact]
    public void TheRendererHandsOnWhatStandsInTheWorld()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        var cache = new GameFileCache(1024 * 1024, 10, "", false, "", false, "");
        T Call<T>(Renderer renderer, string name, params object?[] arguments)
        {
            return (T)typeof(Renderer).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, arguments)!;
        }
        var failures = new List<string>();
        var viewer = new Renderer(null!, cache);
        var world = new Renderer(null!, cache);
        world.UseGpuScene(failures.Add);
        var model = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var chosen = TestModels.Create(test.Device, TestModels.Box(test.Device));
        world.SelectedDrawable = chosen.Key;
        foreach (var renderer in new[] { viewer, world })
        {
            Call<object>(renderer, "CreateShaders", test.Device);
            renderer.shaders.shadows = true;
            renderer.shaders.BeginGpuScene();
        }
        Assert.Null(viewer.shaders.GpuScene);
        var entity = new YmapEntityDef();
        Assert.True(Call<bool>(viewer, "RenderRenderable", model, null, entity));
        Assert.Null(model.GpuModel);

        // for each batch, how many geometries the GPU draws, and then those of the CPU, with whether the GPU knows the entity
        List<object> Draw()
        {
            world.shaders.BeginGpuScene();
            foreach (var bucket in world.shaders.RenderBuckets)
            {
                bucket.Clear();
            }
            foreach (var (renderable, placed) in new (Renderable, YmapEntityDef?)[] { (model, entity), (model, new()), (model, entity), (model, null), (chosen, new()) })
            {
                Assert.True(Call<bool>(world, "RenderRenderable", renderable, null, placed));
            }
            return [.. world.shaders.RenderBuckets.SelectMany(bucket => bucket.Batches.Values).SelectMany(batch => batch.Geometries.Select(geometry => (object)(geometry.Inst.GpuInstance != null)).Prepend(batch.Draws.Count))];
        }
        Assert.Equal([2, false, false, false], Draw());
        Assert.Equal((1, 2), (world.shaders.GpuScene!.ModelCount, world.shaders.GpuScene.InstanceCount));

        // a failure counts for the window, also when its shaders are made again
        test.Device.BindingTier = D12.ResourceBindingTier.Tier1;
        world.shaders.DisposeGpuScene();
        Assert.Equal([0, false, false, false, false, false], Draw());
        Assert.Contains("tier 1", Assert.Single(failures));
        test.Device.BindingTier = D12.ResourceBindingTier.Tier3;
        world.shaders.Dispose();
        Call<object>(world, "CreateShaders", test.Device);
        world.shaders.shadows = true;
        Assert.Equal([0, false, false, false, false, false], Draw());
        Assert.Single(failures);
        world.shaders.Dispose();
        viewer.shaders.Dispose();
        Free([model, chosen], []);
    }

    /// <summary>The GPU may only repeat the test of the CPU for what the CPU has tested, and with the same box.</summary>
    [Fact]
    public void OnlyWhatTheCpuFoundInViewIsTestedAgain()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        var renderer = new Renderer(null!, new GameFileCache(1024 * 1024, 10, "", false, "", false, "")) { PicksOnCpu = true };
        renderer.UseGpuScene(_ => { });
        typeof(Renderer).GetMethod("CreateShaders", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [test.Device]);
        var camera = renderer.camera;
        camera.OnWindowResize(1280, 720);
        camera.SetAuthoredPose(Vector3.Zero, Quaternion.RotationAxis(Vector3.UnitX, -MathUtil.PiOverTwo));
        camera.Update(1 / 60f);
        var model = TestModels.Create(test.Device, TestModels.Box(test.Device));
        YmapEntityDef Create(float y) => new()
        {
            Archetype = new Archetype(),
            LodManagerRenderable = model,
            Position = new Vector3(0, y, 0),
            Scale = Vector3.One,
            Orientation = Quaternion.Identity,
            BBCenter = new Vector3(0, y, 0),
            BBExtent = Vector3.One,
            BBMin = new Vector3(-9999),
            BBMax = new Vector3(9999),
            LodDist = 1e6f,
        };
        var (inside, behind, thrown) = (Create(20), Create(-20), Create(0));
        thrown.BBCenter = new Vector3(0, -500, 0); // nobody keeps this up to date
        var lamp = Create(-30); // only its light is in view
        (lamp.Lights, lamp.LightsBBCenter, lamp.LightsBBExtent) = ([new YmapEntityDef.LightInstance()], new Vector3(0, 20, 0), Vector3.One);
        var interior = Create(10);
        interior.LodManagerRenderable = null;
        interior.IsMlo = true;
        interior.MloInstance = (MloInstanceData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MloInstanceData));
        interior.MloInstance.Entities = [inside, behind, lamp];
        var ymap = new YmapFile { AllEntities = [interior], RootEntities = [interior], HasChanged = true };
        var bullet = new Entity { EntityDef = thrown };

        uint?[] Draw()
        {
            YmapEntityDef[] entities = [inside, behind, lamp, thrown];
            foreach (var entity in entities)
            {
                entity.LodManagerRenderable = model;
            }
            renderer.shaders.BeginGpuScene();
            renderer.RenderWorld(new Dictionary<MetaHash, YmapFile> { [1] = ymap }, [bullet]);
            var instances = model.GpuModel?.Instances;
            return [.. entities.Select(entity => instances != null && instances.TryGetValue(entity, out var found) ? found.Draw.Boxes : (uint?)null)];
        }
        Assert.Equal([1u, null, 2u, 0u], Draw());
        renderer.MapViewEnabled = camera.IsMapView = true; // shows interiors as a whole
        Assert.Equal([0u, 0u, 0u, 0u], Draw());
        renderer.shaders.Dispose();
        model.Unload();
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ShadowsCanBeTurnedOffAndOn(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new ShadowRig(test, true);
        using var old = new ShadowRig(test, false);
        var model = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var world = new List<Placed> { new(model, Vector3.Zero) };
        Compare(rig, old, world);
        var scene = rig.Scene;
        rig.Shaders.shadows = false;
        rig.Shaders.BeginGpuScene();
        Assert.NotNull(rig.Scene); // it draws more than shadows
        rig.Shaders.shadows = true;
        Compare(rig, old, world);
        Assert.Same(scene, rig.Scene);
        Assert.Empty(rig.Failures);
        model.Unload();
    }
}
