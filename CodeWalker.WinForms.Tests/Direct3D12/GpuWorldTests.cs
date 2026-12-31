using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What the GPU scene draws in the world view has to be the same as on the old path, in every target.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuWorldTests(ITestOutputHelper output)
{
    /// <summary>The same view, drawn with and without the GPU scene.</summary>
    private sealed class Pair(TestDevice test, TestAdapter adapter, bool deferred = true, bool hdr = true, bool shadows = false, int samples = 1) : IDisposable
    {
        public readonly WorldRig New = new(test, true, deferred, hdr, shadows, samples);
        public readonly WorldRig Old = new(test, false, deferred, hdr, shadows, samples);
        /// <summary>Samples that the two versions of a shader rounded in different ways.</summary>
        public int Rounded;
        public int Draws => New.Batches.Sum(batch => batch.Draws.Count);
        public int Runs => New.Batches.Sum(batch => batch.Runs.Count);
        /// <summary>Runs that would be one with the run before it, if nothing on the old path lay between them.</summary>
        public int Splits => New.Batches.Sum(batch => Enumerable.Range(1, Math.Max(0, batch.Runs.Count - 1)).Count(i => batch.Runs[i].Shape == batch.Runs[i - 1].Shape));
        public int OldDraws => New.Batches.Sum(batch => batch.Geometries.Count);

        public void Both(Action<WorldRig> action)
        {
            action(New);
            action(Old);
        }

        public Picture Compare(params Placed[] world) => Compare((IReadOnlyCollection<Placed>)world);

        public Picture Compare(IReadOnlyCollection<Placed> world, string what = "")
        {
            var expected = Old.DrawAndRead([.. world]);
            var shadows = Old.Shaders.shadows ? Old.ReadShadows() : null;
            var actual = New.DrawAndRead([.. world]);
            if (shadows != null)
            {
                Assert.True(shadows.AsSpan().SequenceEqual(New.ReadShadows()), "The shadow map is different.");
            }
            Rounded += AssertEqual(adapter, deferred, expected, actual, what);
            Assert.Null(Old.Shaders.GpuScene);
            if (!New.Shaders.shadows) // the number of those is from an earlier frame
            {
                Assert.Equal(Old.Shaders.RenderedGeometries, New.Shaders.RenderedGeometries);
            }
            return expected;
        }

        public void Dispose()
        {
            New.Dispose();
            Old.Dispose();
        }
    }

    /// <summary>The drivers of real graphics cards optimise the two versions of a pixel shader differently.</summary>
    /// <returns>How many samples are off by the last digit.</returns>
    private static int AssertEqual(TestAdapter adapter, bool deferred, Picture expected, Picture actual, string what)
    {
        switch (adapter)
        {
            case TestAdapter.Warp:
                actual.AssertSame(expected, what);
                return 0;
            case TestAdapter.Nvidia when deferred:
                return actual.AssertClose(expected, what, 1.01f / 255, 0.001f);
            case TestAdapter.Amd when deferred:
                return actual.AssertClose(expected, what, 1.01f / 255, 0.01f);
            default: // floating point, so nearly every last digit is different
                return actual.AssertClose(expected, what, 1.01f / 255, 1);
        }
    }

    private static Quaternion Turn(Random random) => Quaternion.RotationYawPitchRoll(random.NextSingle() * 6, random.NextSingle() * 6, random.NextSingle() * 6);

    /// <summary>Boxes next to each other that fill the view, each with an own geometry and place.</summary>
    private static List<Placed> Fill(TestDevice test, Random random, IReadOnlyList<RenderableGeometry> geometries, float distance = 13)
    {
        var world = new List<Placed>();
        for (var i = 0; i < geometries.Count; i++)
        {
            var model = TestModels.Create(test.Device, geometries[i]);
            if (random.Next(3) == 0)
            {
                model.HasTransforms = model.HDModels[0].UseTransform = true;
                model.HDModels[0].Transform = Matrix.RotationZ(random.NextSingle()) * Matrix.Translation(random.NextSingle() - 0.5f, 0, 0.2f);
            }
            world.Add(new Placed(model, new Vector3(i % 8 * 2.1f - 7.3f, distance + random.NextSingle(), i / 8 % 5 * 1.9f - 3.8f))
            {
                Orientation = Turn(random),
                Scale = new Vector3(new Vector2(0.7f + random.NextSingle() * 0.5f), 0.7f + random.NextSingle() * 0.6f),
                Tint = (uint)random.Next(6),
                Interior = random.Next(3) == 0,
                Ambient = random.Next(2) == 0 ? null : new Vector2(random.NextSingle(), random.NextSingle()),
            });
        }
        return world;
    }

    private static VertexType[] GetTypes(GpuMaterial material) => [.. GpuShape.All.Keys.Where(key => key.Material == material).Select(key => key.Type)];

    /// <summary>What each pass draws: the shaders and render buckets that lead there.</summary>
    private static (ShaderFamily Family, GpuMaterial Material, uint[] Shaders, byte[] Buckets)[] GetPasses()
    {
        var known = TestMaterials.Shaders;
        return
        [
            (ShaderFamily.Basic, GpuMaterial.Basic, [.. known[ShaderFamily.Basic], .. known[ShaderFamily.Glass]], [0, 4, 5]),
            (ShaderFamily.Cutout, GpuMaterial.Basic, [.. known[ShaderFamily.Basic], .. known[ShaderFamily.Alpha]], [3]),
            (ShaderFamily.Trees, GpuMaterial.Trees, known[ShaderFamily.Trees], [0, 1, 3]),
            (ShaderFamily.TreesLod, GpuMaterial.TreesLod, known[ShaderFamily.TreesLod], [0, 3]),
            (ShaderFamily.Terrain, GpuMaterial.Terrain, known[ShaderFamily.Terrain], [0]),
            (ShaderFamily.Decal, GpuMaterial.Basic, [.. known[ShaderFamily.Decal], .. known[ShaderFamily.Decal], .. known[ShaderFamily.Basic]], [2]),
            (ShaderFamily.Alpha, GpuMaterial.Basic, known[ShaderFamily.Alpha], [6]),
            (ShaderFamily.Glass, GpuMaterial.Basic, known[ShaderFamily.Glass], [6]),
        ];
    }

    private static List<RenderableGeometry> CreateGeometries(TestDevice test, Random random, RenderableTexture?[] textures, (ShaderFamily, GpuMaterial Material, uint[] Shaders, byte[] Buckets) pass, int count, int missing = 3)
    {
        var types = GetTypes(pass.Material);
        var first = random.Next(types.Length);
        return [.. Enumerable.Range(first, count).Select(i => TestMaterials.Create(test.Device, random, textures, pass.Shaders[random.Next(pass.Shaders.Length)], pass.Buckets[random.Next(pass.Buckets.Length)],
            types[i % types.Length], missing))];
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void EachFamilyLooksTheSame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(1);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        foreach (var deferred in new[] { true, false })
        {
            using var pair = new Pair(test, adapter, deferred, shadows: true);
            foreach (var pass in GetPasses())
            {
                for (var round = 0; round < 4; round++)
                {
                    var world = new List<Placed>();
                    var blended = pass.Family is ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass;
                    if (blended) // needs something below it, and lies on top of others of its kind
                    {
                        world.AddRange(Fill(test, random, CreateGeometries(test, random, textures, GetPasses()[0], 40)));
                    }
                    world.AddRange(Fill(test, random, CreateGeometries(test, random, textures, pass, blended ? 80 : 40), blended ? 11 : 13));
                    var picture = pair.Compare(world, $"{pass.Family}, round {round}, deferred {deferred}.");
                    Assert.Empty(pair.New.Failures);
                    if (deferred)
                    {
                        Assert.InRange(picture.Covered, 2000, picture.Width * picture.Height);
                    }
                    Assert.Equal((world.Count, 0), (pair.Draws, pair.OldDraws));
                    Assert.Contains(pair.New.Shaders.RenderBuckets, bucket => bucket.GetBatches(pass.Family)!.Count > 0);
                    world.ForEach(placed => placed.Renderable.Unload());
                }
            }
            output.WriteLine($"{pair.Rounded} samples rounded differently");
        }
    }

    /// <summary>Something of every family, with those that blend in front of the others and across each other.</summary>
    private static List<Placed> Mix(TestDevice test, Random random, RenderableTexture?[] textures, int missing = 2)
    {
        var world = new List<Placed>();
        foreach (var pass in GetPasses())
        {
            var blended = pass.Family is ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass;
            var part = Fill(test, random, CreateGeometries(test, random, textures, pass, 40, missing), blended ? 11 : 13);
            random.Shuffle(CollectionsMarshal.AsSpan(part));
            world.AddRange(part.Take(blended ? 20 : 10));
        }
        return world;
    }

    private static void Free(IEnumerable<Placed> world)
    {
        foreach (var renderable in world.Select(placed => placed.Renderable).Distinct())
        {
            renderable.Cloth = null;
            renderable.Unload();
        }
    }

    public static TheoryData<TestAdapter, bool, bool, bool, int> Targets()
    {
        var result = new TheoryData<TestAdapter, bool, bool, bool, int>();
        foreach (var adapter in Enum.GetValues<TestAdapter>())
        {
            if (new AdapterDataAttribute(adapter).Skip == null)
            {
                // deferred, HDR, shadows, samples
                result.Add(adapter, true, true, true, 1);
                result.Add(adapter, true, false, false, 4);
                result.Add(adapter, false, true, false, 1);
                result.Add(adapter, false, false, true, 4);
            }
        }
        return result;
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void EverySettingLooksTheSame(TestAdapter adapter, bool deferred, bool hdr, bool shadows, int samples)
    {
        using var test = new TestDevice(adapter);
        using var pair = new Pair(test, adapter, deferred, hdr, shadows, samples);
        var random = new Random(2);
        var textures = TestMaterials.CreateTextures(test.Device, 9, 32);
        var world = Mix(test, random, textures);
        var usual = pair.Compare(world, "As usual.");
        Assert.Equal((world.Count, 0), (pair.Draws, pair.OldDraws));

        void Check(string what, Action<ShaderManager> change, Action<ShaderManager> restore)
        {
            pair.Both(rig => change(rig.Shaders));
            var picture = pair.Compare(world, what);
            Assert.True(!usual.SameAs(picture), what + " This changes nothing.");
            Assert.Equal(world.Count, pair.Draws);
            pair.Both(rig => restore(rig.Shaders));
        }
        void CheckMode(WorldRenderMode mode, ShaderParamNames sampler = ShaderParamNames.DiffuseSampler, int coordinate = 1, int colour = 1)
        {
            Check($"{mode}, {sampler}, {coordinate}, {colour}.", shaders =>
            {
                (shaders.RenderMode, shaders.RenderTextureSampler, shaders.RenderTextureSamplerCoord) = (mode, sampler, coordinate);
                (shaders.RenderTextureCoordIndex, shaders.RenderVertexColourIndex) = (coordinate, colour);
            }, shaders => shaders.RenderMode = WorldRenderMode.Default);
        }

        CheckMode(WorldRenderMode.VertexNormals);
        CheckMode(WorldRenderMode.VertexTangents);
        CheckMode(WorldRenderMode.VertexColour);
        CheckMode(WorldRenderMode.VertexColour, colour: 2);
        CheckMode(WorldRenderMode.TextureCoord);
        CheckMode(WorldRenderMode.TextureCoord, coordinate: 2);
        CheckMode(WorldRenderMode.TextureCoord, coordinate: 3);
        CheckMode(WorldRenderMode.SingleTexture);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.DiffuseSampler, 2);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.BumpSampler);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.TintPaletteSampler, 3);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.TextureSampler_layer2);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.BumpSampler_layer1);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.heightMapSamplerLayer3);
        CheckMode(WorldRenderMode.SingleTexture, ShaderParamNames.lookupSampler);
        Check("Wireframe.", shaders => shaders.wireframe = true, shaders => shaders.wireframe = false);
        Check("Without anisotropic filtering.", shaders => shaders.AnisotropicFiltering = false, shaders => shaders.AnisotropicFiltering = true);
        Check("Without specular light.", shaders => shaders.GlobalLights.SpecularEnabled = false, shaders => shaders.GlobalLights.SpecularEnabled = true);
        pair.Compare(world, "As usual again.").AssertSame(usual);

        pair.Both(rig => (rig.Wind, rig.Time) = (new Vector4(0.9f, -0.4f, 1.1f, 0.6f), 47.1));
        var windy = pair.Compare(world, "Another wind.");
        Assert.False(usual.SameAs(windy));
        foreach (var place in new[] { new Vector3(0.7f, -3, 0.4f), new Vector3(-1.2f, 2, -0.9f), new Vector3(4321.7f, -1234.5f, 77.7f) })
        {
            if (place.X > 100)
            {
                world.ForEach(placed => placed.Position += place);
            }
            pair.Both(rig => rig.Look(place));
            Assert.False(windy.SameAs(pair.Compare(world, $"From {place}.")));
        }
        Assert.Empty(pair.New.Failures);
        output.WriteLine($"{pair.Rounded} samples rounded differently");
        Free(world);
    }

    public static TheoryData<TestAdapter, UpscaleMode> Upscalers()
    {
        var result = new TheoryData<TestAdapter, UpscaleMode>();
        foreach (var (adapter, mode) in new[] { (TestAdapter.Nvidia, UpscaleMode.DlssQuality), (TestAdapter.Nvidia, UpscaleMode.FsrPerformance), (TestAdapter.Amd, UpscaleMode.FsrQuality) })
        {
            if (new AdapterDataAttribute(adapter).Skip == null)
            {
                result.Add(adapter, mode);
            }
        }
        return result;
    }

    [Theory]
    [MemberData(nameof(Upscalers))]
    public void AnUpscalerGetsTheSamePictures(TestAdapter adapter, UpscaleMode mode)
    {
        using var test = new TestDevice(adapter);
        using var pair = new Pair(test, adapter, shadows: true);
        var world = Mix(test, new Random(4), TestMaterials.CreateTextures(test.Device, 9, 32));
        pair.Both(rig => rig.Shaders.UpscaleMode = mode);
        Picture? last = null;
        for (var frame = 0; frame < 6; frame++)
        {
            var picture = pair.Compare(world, $"Frame {frame}.");
            Assert.True(pair.New.Shaders.Upscaling && pair.Old.Shaders.Upscaling);
            Assert.False(last?.SameAs(picture) ?? false, "The camera does not jitter.");
            Assert.Equal((world.Count, 0), (pair.Draws, pair.OldDraws));
            last = picture;
        }
        Assert.Empty(pair.New.Failures);
        Free(world);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatLiesInTheSamePlaceKeepsItsOrder(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(5);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        foreach (var deferred in new[] { true, false })
        {
            using var pair = new Pair(test, adapter, deferred);
            foreach (var pass in GetPasses())
            {
                // Six layers with exactly the same surface: which shows depends on the order alone.
                var world = Fill(test, random, CreateGeometries(test, random, textures, GetPasses()[0], 20));
                var ground = world.Count;
                var layers = new List<Placed>();
                for (var place = 0; place < 20; place++)
                {
                    var position = new Vector3(place % 5 * 2.6f - 5.2f, 10.5f, place / 5 * 2 - 3);
                    var kind = (pass.Family, pass.Material, new[] { pass.Shaders[random.Next(pass.Shaders.Length)] }, new[] { pass.Buckets[random.Next(pass.Buckets.Length)] }); // one batch
                    var geometries = CreateGeometries(test, random, textures, kind, 6, 0);
                    foreach (var geometry in geometries)
                    {
                        geometry.DrawableGeom!.Shader!.EntriesBlock = geometries[0].DrawableGeom!.Shader!.EntriesBlock; // which has the size of distant trees
                        layers.Add(new Placed(TestModels.Create(test.Device, geometry), position) { Entity = random.Next(4) == 0 ? null : new YmapEntityDef(), Tint = (uint)random.Next(4) });
                    }
                }
                random.Shuffle(CollectionsMarshal.AsSpan(layers));
                world.AddRange(layers);
                var first = pair.Compare(world, $"{pass.Family}, deferred {deferred}.");
                Assert.Equal((world.Count(placed => placed.Entity != null), world.Count(placed => placed.Entity == null)), (pair.Draws, pair.OldDraws));
                output.WriteLine($"{pass.Family}: {pair.Draws} draws in {pair.Runs} runs, {pair.Splits} of them because of the {pair.OldDraws} on the old path");
                world.Reverse(ground, layers.Count);
                Assert.False(first.SameAs(pair.Compare(world, $"{pass.Family}, the other way round, deferred {deferred}.")), $"The order of {pass.Family} makes no difference.");
                Assert.Empty(pair.New.Failures);
                Free(world);
            }
        }
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void SpecialObjectsAreDrawnOnceAndByTheOldPath(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var pair = new Pair(test, adapter, shadows: true);
        var random = new Random(6);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        for (var round = 0; round < 4; round++)
        {
            var world = Mix(test, random, textures);
            var special = 0;
            void Special(Placed placed)
            {
                special++;
                placed.Position.Y -= 1;
                world.Insert(random.Next(world.Count), placed);
            }
            foreach (var placed in world.Where(_ => random.Next(6) == 0).ToList())
            {
                special++;
                switch (random.Next(4))
                {
                    case 0:
                        placed.Entity = null; // not of the map
                        break;
                    case 1:
                        placed.Renderable.HasAnims = true;
                        break;
                    case 2:
                        placed.Renderable.Cloth = (ClothInstance)RuntimeHelpers.GetUninitializedObject(typeof(ClothInstance));
                        break;
                    default: // the same entity again, somewhere else
                        world.Add(new Placed(placed.Renderable, placed.Position + new Vector3(0.4f, -1, 0.3f)) { Entity = placed.Entity, Orientation = placed.Orientation });
                        break;
                }
            }
            foreach (var (shader, bucket, type) in new (uint, byte, VertexType)[]
            {
                (0, 0, VertexType.PBBNCT), (TestModels.Hair, 3, VertexType.Default), (TestModels.Cable, 0, VertexType.Default), (3333227093, 0, VertexType.Default), (1529202445, 0, VertexType.Default),
                (12345, 0, VertexType.Default), (12345, 2, VertexType.DefaultEx), (2021887493, 1, VertexType.Default), (3928756789, 1, VertexType.DefaultEx), (2219447268, 3, VertexType.Default),
            })
            {
                var geometry = TestMaterials.Create(test.Device, random, textures, shader, bucket, type, 0);
                Special(new Placed(TestModels.Create(test.Device, geometry), new Vector3(random.NextSingle() * 10 - 5, 10, random.NextSingle() * 6 - 3)) { Orientation = Turn(random) });
            }
            // both kinds in one model
            var both = TestModels.Create(test.Device, TestMaterials.Create(test.Device, random, textures, 0, 0, VertexType.Default, 0), TestMaterials.Create(test.Device, random, textures, 0, 0, VertexType.PBBNCT, 0));
            Special(new Placed(both, new Vector3(0, 9, 0)) { Orientation = Turn(random) });

            pair.Compare(world, $"Round {round}.");
            Assert.Equal(world.Count - special + 1, pair.Draws);
            Assert.Equal(special, pair.OldDraws);
            output.WriteLine($"{pair.Draws} draws in {pair.Runs} runs, {pair.Splits} of them because of the {pair.OldDraws} on the old path");

            // animations start and end between two frames
            foreach (var placed in world.Where(_ => random.Next(4) == 0))
            {
                placed.Renderable.HasAnims = !placed.Renderable.HasAnims;
            }
            pair.Compare(world, $"Round {round}, other animations.");
            Assert.Equal(world.Count + 1, pair.Draws + pair.OldDraws);
            Free(world);
        }
        Assert.Empty(pair.New.Failures);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheGpuFindsTheSameInViewAsTheCpu(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new WorldRig(test, true, shadows: false);
        var random = new Random(7);
        var model = TestModels.Create(test.Device, TestModels.Box(test.Device, size: 0.05f));
        Vector3 Next(float range) => new(random.NextFloat(-range, range), random.NextFloat(-range, range), random.NextFloat(-range, range));
        var seen = 0;
        foreach (var centre in new[] { Vector3.Zero, new Vector3(-812.3f, 2345.6f, 41.7f) })
        {
            rig.Camera.SetAuthoredPose(centre, Turn(random));
            rig.Camera.Update(1 / 60f);
            var view = rig.Camera.ViewFrustum;
            var world = new List<Placed>();
            for (var i = 0; i < 6000; i++)
            {
                var placed = new Placed(model, centre + Next(60)) { InView = i % 10 != 0 };
                var entity = placed.Entity!;
                entity.BBExtent = new Vector3(random.NextFloat(0, 9), random.NextFloat(0, 9), random.NextFloat(0, 9));
                entity.BBCenter = placed.Position;
                if (i % 2 == 0) // as close to a plane as numbers get
                {
                    var plane = view.Planes[random.Next(5)];
                    var reach = Vector3.Dot(entity.BBExtent, new Vector3(Math.Abs(plane.Normal.X), Math.Abs(plane.Normal.Y), Math.Abs(plane.Normal.Z)));
                    var offset = entity.BBCenter - view.Position;
                    entity.BBCenter -= plane.Normal * (Vector3.Dot(offset, plane.Normal) + reach) / Vector3.Dot(plane.Normal, plane.Normal);
                }
                if (i % 5 == 0)
                {
                    entity.Lights = [];
                    entity.LightsBBCenter = centre + Next(60);
                    entity.LightsBBExtent = entity.BBExtent * 2;
                }
                world.Add(placed);
            }
            rig.Draw(world);
            var commands = test.Read<uint>(rig.Shaders.GpuScene!.DrawCommands!, world.Count * IndirectCommands.MaterialDrawStride / 4);
            rig.Present();
            Assert.Equal(world.Count, rig.Batches.Sum(batch => batch.Draws.Count));
            var close = 0;
            for (var i = 0; i < world.Count; i++)
            {
                var command = commands.AsSpan(i * IndirectCommands.MaterialDrawStride / 4, IndirectCommands.MaterialDrawStride / 4);
                var entity = world[i].Entity!;
                Assert.Equal((uint)model.GpuModel!.Instances[entity].Slot, command[10]);
                Assert.Equal(36u, command[14]);
                var expected = !world[i].InView || RenderLodManager.EntityInFrustum(rig.Camera, entity);
                Assert.True((expected ? 1u : 0) == command[15], $"Entity {i}: {command[15]} instances.");
                seen += expected ? 1 : 0;
                close += i % 2 == 0 && expected ? 1 : 0;
            }
            Assert.InRange(close, 300, 2700); // the rounding goes either way
        }
        Assert.InRange(seen, 2000, 10000);
        Assert.Empty(rig.Failures);
        model.Unload();
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatIsOutOfViewIsNotDrawn(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var pair = new Pair(test, adapter);
        var world = Mix(test, new Random(8), TestMaterials.CreateTextures(test.Device, 9));
        var usual = pair.Compare(world, "All.");
        for (var i = 0; i < world.Count; i++)
        {
            world[i].InView = true;
            world[i].Entity!.BBExtent = Vector3.One;
            world[i].Entity!.BBCenter = i % 3 == 0 ? new Vector3(0, -50, 0) : new Vector3(0, 10, 0); // the CPU would not have picked every third
        }
        var expected = pair.Old.DrawAndRead([.. world.Where((_, i) => i % 3 != 0)]);
        var actual = pair.New.DrawAndRead([.. world]);
        AssertEqual(adapter, true, expected, actual, "Without what is behind the camera.");
        Assert.False(usual.SameAs(actual));
        Assert.Equal(world.Count, pair.Draws);
        Free(world);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ChangesShowInTheSameFrame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var pair = new Pair(test, adapter, shadows: true);
        var random = new Random(9);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        var passes = GetPasses();
        var world = Mix(test, random, textures);
        RenderableGeometry Next() => world[random.Next(world.Count)].Renderable.HDModels[0].Geometries[0];

        void Edit(bool late)
        {
            var geometry = Next();
            var shader = geometry.DrawableGeom!.Shader!;
            switch (random.Next(late ? 11 : 12))
            {
                case 0: // other parameters
                    TestMaterials.Change(geometry, random, textures);
                    break;
                case 1: // one of them
                    geometry.bumpiness = random.NextSingle() * 2;
                    geometry.TreeAlphaTest = random.NextSingle();
                    geometry.Changed();
                    break;
                case 2: // another shader, maybe of another family
                    var pass = passes[random.Next(passes.Length)];
                    shader.FileName = pass.Shaders[random.Next(pass.Shaders.Length)];
                    shader.DrawBucket = pass.Buckets[random.Next(pass.Buckets.Length)];
                    break;
                case 3:
                    shader.DrawBucket = (byte)random.Next(4);
                    break;
                case 4 when geometry.RenderableTextures.Length > 0: // as the renderer picks them for each frame
                    geometry.RenderableTextures[random.Next(geometry.RenderableTextures.Length)] = textures[random.Next(textures.Length)];
                    break;
                case 5 when geometry.RenderableTexturesHD.Length > 0:
                    geometry.RenderableTexturesHD[random.Next(geometry.RenderableTexturesHD.Length)] = textures[random.Next(textures.Length)];
                    break;
                case 6: // the content thread unloads one
                    var texture = textures[random.Next(12)]!;
                    texture.Unload();
                    break;
                case 7: // and loads another
                    var index = random.Next(12);
                    if (!textures[index]!.IsLoaded)
                    {
                        var loaded = TestModels.Texture(test.Device, 100 + random.Next(100), false, 8);
                        textures[index]!.Texture2D = loaded.Texture2D;
                        textures[index]!.ShaderResourceView = loaded.ShaderResourceView;
                        textures[index]!.IsLoaded = true;
                    }
                    break;
                case 8:
                    var tree = world.Select(placed => placed.Renderable.HDModels[0].Geometries[0]).First(found => found.VertexType == VertexType.PNCCTTTT);
                    if (tree.DrawableGeom!.Shader!.FileName == TestMaterials.TreesLod2)
                    {
                        TestMaterials.ChangeParameters(tree, random);
                    }
                    break;
                case 9:
                    var model = world[random.Next(world.Count)].Renderable;
                    model.HasTransforms = model.HDModels[0].UseTransform = random.Next(3) > 0;
                    model.HDModels[0].Transform = Matrix.Translation(random.NextSingle(), 0, random.NextSingle());
                    break;
                case 10:
                    world[random.Next(world.Count)].Renderable.HasAnims ^= true;
                    break;
                case 11: // moved
                    var placed = world[random.Next(world.Count)];
                    placed.Orientation = Turn(random);
                    placed.Tint = (uint)random.Next(6);
                    placed.Interior = !placed.Interior;
                    placed.Ambient = new Vector2(random.NextSingle(), random.NextSingle());
                    break;
            }
        }

        // late: after everything was enqueued, for example on another thread
        foreach (var late in new[] { false, true })
        {
            for (var frame = 0; frame < 24; frame++)
            {
                if (late)
                {
                    // Both rigs have to draw the same: the second enqueues with the shaders as they were, too.
                    var shaders = world.Select(placed => placed.Renderable.HDModels[0].Geometries[0].DrawableGeom!.Shader!).ToList();
                    List<(MetaHash File, byte Bucket)> Get() => [.. shaders.Select(shader => (shader.FileName, shader.DrawBucket))];
                    void Set(List<(MetaHash File, byte Bucket)> values)
                    {
                        for (var i = 0; i < shaders.Count; i++)
                        {
                            (shaders[i].FileName, shaders[i].DrawBucket) = values[i];
                        }
                    }
                    var before = Get();
                    pair.New.Enqueued = () =>
                    {
                        for (var i = 0; i < 8; i++)
                        {
                            Edit(true);
                        }
                    };
                    var actual = pair.New.DrawAndRead([.. world]);
                    var after = Get();
                    Set(before);
                    pair.Old.Enqueued = () => Set(after);
                    AssertEqual(adapter, true, pair.Old.DrawAndRead([.. world]), actual, $"Frame {frame}, late.");
                    pair.Both(rig => rig.Enqueued = null);
                }
                else
                {
                    for (var i = 0; i < 8; i++)
                    {
                        Edit(false);
                    }
                    pair.Compare(world, $"Frame {frame}.");
                    AssertUpToDate(pair.New.Shaders.GpuScene!);
                    if (frame % 8 == 7)
                    {
                        CheckTables(test, pair.New);
                    }
                }
                Assert.Equal(world.Count, pair.Draws + pair.OldDraws);
                Assert.Empty(pair.New.Failures);
                if (frame % 6 == 5) // some are unloaded, and others come
                {
                    Free(world.Take(30));
                    world.RemoveRange(0, 30);
                    world.AddRange(Mix(test, random, textures).Take(30));
                }
            }
        }
        Free(world);
        Assert.Equal((0, 0, 0), (pair.New.Shaders.GpuScene!.ModelCount, pair.New.Shaders.GpuScene.InstanceCount, pair.New.Shaders.GpuScene.TextureCount));
    }

    /// <summary>The rows must be the same if all of them are made again.</summary>
    private static void AssertUpToDate(GpuScene scene)
    {
        var (meshes, materials, constants) = (scene.Meshes.Rows.ToArray(), scene.Materials.Rows.ToArray(), scene.MaterialConstants.Rows.ToArray());
        var settings = typeof(GpuScene).GetField("settings", BindingFlags.Instance | BindingFlags.NonPublic)!;
        settings.SetValue(scene, (int)settings.GetValue(scene)! + 1);
        scene.Prepare();
        Assert.Equal(meshes, scene.Meshes.Rows.ToArray());
        Assert.Equal(materials, scene.Materials.Rows.ToArray());
        Assert.True(MemoryMarshal.AsBytes(constants.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(scene.MaterialConstants.Rows)), "Some constants are old.");
    }

    private static void CheckTables(TestDevice test, WorldRig rig)
    {
        var scene = rig.Shaders.GpuScene!;
        Assert.Equal(scene.Entities.Rows.ToArray(), test.Read<EntityRow>(scene.Entities.Buffer, scene.Entities.Count));
        Assert.Equal(scene.EntityDraws.Rows.ToArray(), test.Read<EntityDrawRow>(scene.EntityDraws.Buffer, scene.EntityDraws.Count));
        Assert.Equal(scene.Meshes.Rows.ToArray(), test.Read<MeshRow>(scene.Meshes.Buffer, scene.Meshes.Count));
        Assert.True(MemoryMarshal.AsBytes(scene.MaterialConstants.Rows).SequenceEqual(test.Read(scene.MaterialConstants.Buffer, scene.MaterialConstants.Count * Unsafe.SizeOf<MaterialConstants>())));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhereverItFailsNothingIsMissing(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(10);
        var textures = TestMaterials.CreateTextures(test.Device, 9);
        var world = new List<Placed>();
        foreach (var pass in GetPasses())
        {
            // of few shaders, for batches with many draws
            var kind = (pass.Family, pass.Material, random.GetItems(pass.Shaders, 2), pass.Buckets[..1]);
            var blended = pass.Family is ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass;
            world.AddRange(Fill(test, random, CreateGeometries(test, random, textures, kind, 16), blended ? 11 : 13));
        }
        foreach (var placed in world.Where(_ => random.Next(8) == 0))
        {
            placed.Entity = null; // so that some of it is on the old path anyway
        }
        using var old = new WorldRig(test, false);
        var expected = old.DrawAndRead([.. world]);
        var expectedShadows = old.ReadShadows();
        using var oldWithoutShadows = new WorldRig(test, false, shadows: false);
        AssertEqual(adapter, true, expected, oldWithoutShadows.DrawAndRead([.. world]), "Without shadows.");

        void Check(string what, Action<WorldRig> prepare, bool shadows = true)
        {
            using var rig = new WorldRig(test, true, shadows: shadows);
            void Compare(string when)
            {
                AssertEqual(adapter, true, expected, rig.DrawAndRead([.. world]), $"{what}, {when}.");
                if (shadows)
                {
                    Assert.True(expectedShadows.AsSpan().SequenceEqual(rig.ReadShadows()), $"{what}, {when}: the shadow map is different.");
                }
                else
                {
                    Assert.True(oldWithoutShadows.Shaders.RenderedGeometries == rig.Shaders.RenderedGeometries, $"{what}, {when}: {rig.Shaders.RenderedGeometries} geometries were drawn.");
                }
            }
            Compare("before");
            Assert.NotNull(rig.Shaders.GpuScene);
            prepare(rig);
            Compare("when it fails");
            Assert.Null(rig.Shaders.GpuScene);
            Assert.Single(rig.Failures);
            Assert.Equal((0, world.Count), (rig.Batches.Sum(batch => batch.Draws.Count), rig.Batches.Sum(batch => batch.Geometries.Count)));
            Assert.Equal(0, test.Context.Textures.Used);
            Assert.All(world, placed => Assert.True(placed.Renderable.GpuModel == null && placed.Renderable.HDModels[0].Geometries.All(geometry => geometry.GpuMesh == null)));
            rig.Enqueued = null;
            Compare("afterwards");
            Assert.Single(rig.Failures); // off for good
        }
        void Break(WorldRig rig, string field) => typeof(GpuScene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Shaders.GpuScene, null);

        Check("On submission", rig => Break(rig, "frameInstances"));
        Check("In the update", rig => rig.Enqueued = () => Break(rig, "frameModels"));
        Check("Among the shadows", rig => Break(rig, "picked"));
        Check("In the commands", rig => Break(rig, "draws"));
        foreach (var pass in GetPasses())
        {
            // at the first draws of the pass, right after others, and after something of the old path
            var places = 0;
            foreach (var place in new[] { 0, 1, 2 })
            {
                using (var probe = new WorldRig(test, true, shadows: false))
                {
                    probe.DrawAndRead([.. world]);
                    if (Find(probe) == null)
                    {
                        continue; // distant trees all have the same vertices
                    }
                }
                places++;
                Check($"In the pass {pass.Family}, {place}", rig => rig.Enqueued = () =>
                {
                    var (runs, i) = Find(rig)!.Value;
                    runs[i] = runs[i] with { Shape = null! };
                }, false);

                (List<DrawRun> Runs, int Index)? Find(WorldRig rig)
                {
                    foreach (var batch in rig.Batches.Where(batch => ShaderRenderBucket.GetFamily(batch.Key.ShaderFile.Hash, GetBucket(rig, batch)) == pass.Family))
                    {
                        for (var i = 0; i < batch.Runs.Count; i++)
                        {
                            if (place == (i == 0 ? 0 : batch.Runs[i].Before == batch.Runs[i - 1].Before ? 1 : 2))
                            {
                                return (batch.Runs, i);
                            }
                        }
                    }
                    return null;
                }
            }
            Assert.InRange(places, 2, 3);
        }
        Free(world);

        static byte GetBucket(WorldRig rig, ShaderBatch batch) => (byte)rig.Shaders.RenderBuckets.FindIndex(bucket => bucket.Batches.ContainsValue(batch));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TwoWindowsShareADevice_AndOneCloses(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(11);
        var textures = TestMaterials.CreateTextures(test.Device, 9);
        using var pair = new Pair(test, adapter, shadows: true);
        var pictures = new Picture?[2];
        for (var round = 0; round < 3; round++)
        {
            var other = new Pair(test, adapter, round != 1);
            List<Placed>[] worlds = [Mix(test, random, textures), Mix(test, random, textures)];
            for (var frame = 0; frame < 2; frame++)
            {
                pair.Compare(worlds[0], $"Round {round}, frame {frame}.");
                other.Compare(worlds[1], $"Round {round}, frame {frame}, the other window.");
            }
            other.New.Draw(worlds[1]);
            if (round > 0)
            {
                test.Context.Submit(); // and does not wait
            }
            if (round == 1)
            {
                Free(worlds[1]);
            }
            other.Dispose();
            Assert.Equal(pair.New.Shaders.GpuScene!.TextureCount + 1, test.Context.Textures.Used); // and the shadow map
            pair.Compare(worlds[0], $"Round {round}, alone.");
            Assert.Empty(pair.New.Failures.Concat(other.New.Failures));
            Free(worlds[1]);
            Free(worlds[0]);
        }
    }

    [Fact]
    public void ModelsForReflectionsAreDrawnWhenAskedFor()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var pair = new Pair(test, TestAdapter.Warp);
        var world = Mix(test, new Random(12), TestMaterials.CreateTextures(test.Device, 9));
        for (var i = 0; i < world.Count; i += 2)
        {
            world[i].Renderable.HDModels[0].Mask = 2;
        }
        pair.Compare(world, "Only as proxies."); // the renderer does not even enqueue them then
        Assert.Equal((world.Count / 2, world.Count / 2), (pair.Draws, pair.OldDraws));
        pair.New.Shaders.GpuScene!.RenderProxies = true;
        pair.Compare(world, "With proxies.");
        pair.Compare(world, "With proxies.");
        Assert.Equal((world.Count, 0), (pair.Draws, pair.OldDraws));
        Free(world);
    }

    [Fact]
    public void ShadowsCanBeTurnedOffAndOnWhileTheWorldIsDrawn()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var pair = new Pair(test, TestAdapter.Warp, shadows: true);
        var world = Mix(test, new Random(13), TestMaterials.CreateTextures(test.Device, 9));
        pair.Both(rig => rig.Grass.Add(TestModels.Grass(test.Device, new Vector3(0, 9, 0))));
        var first = pair.Compare(world, "With shadows.");
        var scene = pair.New.Shaders.GpuScene;
        for (var i = 0; i < 4; i++)
        {
            pair.Both(rig => rig.Shaders.shadows = i % 2 != 0);
            var picture = pair.Compare(world, $"Shadows {i % 2 != 0}.");
            if (i % 2 != 0)
            {
                picture.AssertSame(first);
            }
            Assert.Same(scene, pair.New.Shaders.GpuScene);
            Assert.Equal(scene!.TextureCount + i % 2, test.Context.Textures.Used);
        }
        Assert.Empty(pair.New.Failures);
        Free(world);
        pair.Both(rig =>
        {
            rig.Grass[0].Renderable.Unload();
            rig.Grass[0].Batch.Unload();
        });
    }
}
