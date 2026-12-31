using System.Runtime.CompilerServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What is hidden behind other things is not drawn, and nobody can see that.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuOcclusionTests(ITestOutputHelper output)
{
    /// <summary>A world that is drawn twice, without what is hidden and with all of it.</summary>
    private sealed class View : IDisposable
    {
        private readonly TestDevice test;

        public readonly Twin World;
        /// <summary>Meshes of the last frame.</summary>
        public int Drawn;
        public int Hidden;
        public int Occluders;
        public int HiddenInAll;
        /// <summary>The models that are needed change from frame to frame, also without anything hidden.</summary>
        public bool IsEdited;
        /// <summary>By which part of its depth something may be nearer in the depth that hides others than in the picture.</summary>
        public float Allowed;
        /// <summary>The most by which it was, and in how many of the samples.</summary>
        public float Nearer;
        public int NearerSamples;
        /// <summary>Those in which both are the same to the last bit, and all that something could be hidden in.</summary>
        public long SameSamples;
        public long Samples;

        public WorldRig Rig => World.Rig.World;
        public Camera Camera => Rig.Camera;
        public GpuWorld Choice => World.Rig.Choice!;
        public GpuScene Scene => Rig.Shaders.GpuScene!;

        public View(TestDevice test, bool deferred = true, bool hdr = true, int samples = 1, int width = 96, int height = 64, bool shadows = false)
        {
            this.test = test;
            World = new Twin(new RendererRig(test, true, new WorldRig(test, true, deferred, hdr, shadows, samples, width, height), false));
        }

        /// <param name="jitter">In pixels, as for the upscalers.</param>
        public void Look(Vector3 from, float yaw = 0, float pitch = 0, Vector2 jitter = default)
        {
            Camera.SetAuthoredPose(from, Quaternion.RotationAxis(Vector3.UnitX, -MathUtil.PiOverTwo + pitch) * Quaternion.RotationAxis(Vector3.UnitZ, yaw));
            Camera.Update(1 / 60f);
            var offset = Matrix.Identity; // as in SceneUpscaler.GetSceneCamera
            offset.M41 = 2 * jitter.X / Rig.Width;
            offset.M42 = -2 * jitter.Y / Rig.Height;
            Camera.ProjMatrix *= offset;
            Camera.ViewProjMatrix *= offset;
            Camera.UpdateProj = true; // so that the next one starts without it
        }

        public Archetype AddModel(params RenderableGeometry[] geometries)
        {
            return World.AddModel(TestModels.Create(test.Device, geometries));
        }

        /// <summary>A solid box whose middle is far from the origin of the mesh.</summary>
        public Archetype AddFarBox(RenderableGeometry geometry, float size, Vector3 offset, Vector3 move)
        {
            var model = TestModels.Create(test.Device, geometry);
            if (move != Vector3.Zero)
            {
                model.HasTransforms = model.HDModels[0].UseTransform = true;
                model.HDModels[0].Transform = Matrix.Translation(move);
            }
            var middle = offset + move;
            return World.AddModel(model, new Archetype { BSCenter = middle, BSRadius = size * 1.8f, BBMin = middle - size, BBMax = middle + size });
        }

        public YmapEntityDef Place(Archetype archetype, Vector3 position, float scale = 1, float height = 0)
        {
            return World.Add(RendererRig.Place(archetype, position, scale: new Vector3(scale, scale, height > 0 ? height : scale)));
        }

        public void FindAll() => WorldTwins.FindAll(World);

        private uint[] Draw(bool hidden, string what)
        {
            if (World.Rig.Choice is { } known)
            {
                known.DrawsHidden = hidden;
            }
            World.Rig.DrawOnly();
            Assert.Empty(Rig.Failures);
            Assert.True(World.Renderer.PickedOnGpu, what);
            var results = test.Read<uint>(Choice.Results!, Choice.Results!.Description.SizeInBytes / sizeof(uint));
            Assert.Equal(0u, results[0]);
            return results;
        }

        /// <summary>Draws a frame as the program does, and then the same one with all that is hidden.</summary>
        public Picture Compare(string what)
        {
            var results = Draw(false, what);
            (Drawn, Hidden, Occluders) = ((int)results[1], (int)results[2], (int)results[3]);
            HiddenInAll += Hidden;
            var (picture, depth) = (Rig.Read(), Rig.ReadDepth());
            var shadows = Rig.Shaders.shadows ? Rig.ReadShadows() : null;
            if (Occluders > 0)
            {
                // all that hides something is in the picture itself, too
                var before = Rig.ReadOcclusionDepth();
                for (var i = 0; i < before.Pixels.Length; i++)
                {
                    var (hides, shown) = (before.Pixels[i].X, depth.Pixels[i].X);
                    Samples += hides > 0 ? 1 : 0;
                    SameSamples += hides > 0 && hides == shown ? 1 : 0;
                    if (hides > shown)
                    {
                        NearerSamples++;
                        Nearer = Math.Max(Nearer, (hides - shown) / shown); // infinite if nothing is there
                    }
                }
                Assert.True(Nearer <= Allowed, $"{what} Something is hidden by what is not there: {NearerSamples} samples are nearer by up to {Nearer}, with {Allowed} allowed.");
            }

            var all = Draw(true, what);
            Assert.True(all[1] == Drawn + Hidden && all[2] == 0, $"{what} {all[1]} meshes, but {Drawn} without {Hidden} that are hidden.");
            Assert.True(IsEdited || all.AsSpan(16).SequenceEqual(results.AsSpan(16)), $"{what} Other models are needed.");
            picture.AssertSame(Rig.Read(), $"{what} {Hidden} are hidden.");
            depth.AssertSame(Rig.ReadDepth(), $"{what} Depth, {Hidden} are hidden.");
            if (shadows != null)
            {
                Assert.True(shadows.AsSpan().SequenceEqual(Rig.ReadShadows()), $"{what} The shadows are different.");
            }
            Choice.DrawsHidden = false;
            return picture;
        }

        /// <summary>Until the GPU has seen what is visible.</summary>
        public int CountHidden(string what)
        {
            Compare(what + " First frame.");
            Compare(what + " Second frame.");
            return Hidden;
        }

        /// <summary>The rows of the mesh and the entity of all that the commands of the last frame draw.</summary>
        public HashSet<(int Mesh, int Entity)> ReadDraws()
        {
            var stride = IndirectCommands.MaterialDrawStride / 4;
            var counts = test.Read<uint>(Choice.ListCounts!, Choice.Lists.Count);
            var commands = test.Read<uint>(Choice.Commands!, Choice.Commands!.Description.SizeInBytes / 4);
            var result = new HashSet<(int, int)>();
            for (var i = 0; i < counts.Length; i++)
            {
                for (var j = 0; j < counts[i]; j++)
                {
                    var command = commands.AsSpan((Choice.Lists[i].First + j) * stride, stride);
                    var address = command[32] | (ulong)command[33] << 32;
                    result.Add(((int)((address - Scene.MaterialConstants.Buffer.BufferCore.Address) / (uint)Unsafe.SizeOf<MaterialConstants>()), (int)command[34]));
                }
            }
            return result;
        }

        public void Dispose() => World.Rig.Dispose();
    }

    private static VertexType TerrainType => GpuShape.All.Keys.First(key => key.Material == GpuMaterial.Terrain).Type;

    private static RenderableGeometry Terrain(TestDevice test, params RenderableTexture?[] layers)
    {
        var result = TestModels.Box(test.Device, TerrainType, shader: TestMaterials.Shaders[ShaderFamily.Terrain][0], solid: true);
        ShaderParamNames[] names = [ShaderParamNames.TextureSampler_layer0, ShaderParamNames.TextureSampler_layer1, ShaderParamNames.TextureSampler_layer2, ShaderParamNames.TextureSampler_layer3];
        TestModels.SetTextures(result, [.. layers.Select((texture, i) => (names[i], texture))]);
        return result;
    }

    /// <summary>A geometry with an arbitrary material that is drawn in this pass.</summary>
    private static RenderableGeometry Create(TestDevice test, Random random, RenderableTexture?[] textures, ShaderFamily family, bool wind = false)
    {
        var geometry = GpuWorldTests.CreateGeometries(test, random, textures, GpuWorldTests.GetPasses().First(pass => pass.Family == family), 1)[0];
        geometry.EnableWind = wind;
        geometry.Changed();
        return geometry;
    }

    /// <summary>Blocks of houses on flat ground, and things with all kinds of materials between and in them.</summary>
    /// <param name="maps">That the houses and the things are spread over.</param>
    private static void AddCity(TestDevice test, View view, Random random, int things = 180, int maps = 1)
    {
        var textures = TestMaterials.CreateTextures(test.Device, 9);
        var solid = Enumerable.Range(0, 4).Select(i => TestModels.Texture(test.Device, 50 + i, false, solid: true)).ToArray();
        Archetype[] houses = [.. solid.Select(texture => view.AddModel(TestModels.Box(test.Device, texture: texture, solid: true))), view.AddModel(Terrain(test, solid[0], solid[1]))];
        var ground = view.AddModel(Terrain(test, solid));
        var models = GpuWorldTests.GetPasses().SelectMany(pass => Enumerable.Range(0, 4).Select(i =>
            view.AddModel([.. GpuWorldTests.CreateGeometries(test, random, pass.Family == ShaderFamily.Terrain ? solid : textures, pass, 1 + i % 2)]))).ToArray();
        var entities = new List<YmapEntityDef> { view.Place(ground, new Vector3(0, 0, -1), 70, 1) };
        for (var x = -3; x <= 3; x++)
        {
            for (var y = -3; y <= 3; y++)
            {
                if (random.Next(5) > 0)
                {
                    var height = random.NextFloat(3, 12);
                    entities.Add(view.Place(houses[random.Next(houses.Length)], new Vector3(x * 16, y * 16, height), random.NextFloat(4, 6.5f), height));
                    entities[^1].SetOrientation(Quaternion.RotationAxis(Vector3.UnitZ, random.Next(3) * MathUtil.PiOverTwo + (random.Next(3) == 0 ? 0.3f : 0)));
                }
            }
        }
        for (var i = 0; i < things; i++)
        {
            var place = GpuChoiceTests.NextPosition(random, 55, 0) + new Vector3(0, 0, random.NextFloat(0, 5));
            entities.Add(view.Place(models[random.Next(models.Length)], place, random.NextFloat(0.2f, 2)));
            entities[^1].SetOrientation(Quaternion.RotationYawPitchRoll(random.NextFloat(0, 6), random.NextFloat(0, 6), random.NextFloat(0, 6)));
        }
        foreach (var part in entities.Select((entity, i) => (entity, i)).GroupBy(pair => pair.i % maps))
        {
            view.World.AddMap(null, [.. part.Select(pair => pair.entity)]);
        }
    }

    private static Vector3 NextPlace(Random random) => new(random.Next(-3, 3) * 16 + 8 + random.NextFloat(-1, 1), random.NextFloat(-60, 40), random.NextFloat(0.5f, 6));

    [Theory]
    [AdapterData(TestAdapter.Warp, true, true, 1, 48, 32, false)] // for the first run of a new shader
    [AdapterData(TestAdapter.Warp, false, false, 4, 48, 33, false)]
    [AdapterData(TestAdapter.Nvidia, true, true, 1, 96, 64, true)]
    [AdapterData(TestAdapter.Nvidia, true, false, 4, 61, 47, false)]
    [AdapterData(TestAdapter.Nvidia, false, true, 1, 97, 35, false)]
    [AdapterData(TestAdapter.Nvidia, false, false, 4, 64, 65, true)]
    [AdapterData(TestAdapter.Amd, true, true, 1, 96, 64, true)]
    [AdapterData(TestAdapter.Amd, true, false, 4, 61, 47, false)]
    [AdapterData(TestAdapter.Amd, false, true, 1, 97, 35, false)]
    [AdapterData(TestAdapter.Amd, false, false, 4, 64, 65, true)]
    public void ACityLooksTheSame(TestAdapter adapter, bool deferred, bool hdr, int samples, int width, int height, bool shadows)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(samples * width);
        using var view = new View(test, deferred, hdr, samples, width, height, shadows);
        AddCity(test, view, random);
        var (place, yaw, drawn) = (NextPlace(random), 0f, 0);
        for (var i = 0; i < 48; i++)
        {
            if (i % 12 == 0) // somewhere else, with what was visible before that
            {
                (place, yaw) = (NextPlace(random), random.NextFloat(-3, 3));
            }
            place += new Vector3(random.NextFloat(-0.5f, 0.5f), random.NextFloat(0, 2), random.NextFloat(-0.2f, 0.2f));
            yaw += random.NextFloat(-0.1f, 0.15f);
            view.Look(place, yaw, random.NextFloat(-0.1f, 0.1f), i % 2 == 0 ? default : SceneUpscaler.GetJitter(i));
            view.Rig.Wind = new Vector4(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 3));
            view.Rig.Time = i * 0.4f;
            view.FindAll();
            view.Compare($"View {i}.");
            drawn += view.Drawn;
        }
        output.WriteLine($"{view.HiddenInAll} hidden and {drawn} drawn");
        Assert.True(view.HiddenInAll > drawn / 3, $"{view.HiddenInAll} hidden and {drawn} drawn");
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void FromAboveAndWithoutPerspective(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(3);
        using var view = new View(test, width: 83, height: 58);
        AddCity(test, view, random);
        var hidden = new int[2];
        for (var i = 0; i < 40; i++)
        {
            var isMap = i / 5 % 2 == 0;
            view.World.Renderer.MapViewEnabled = view.Camera.IsMapView = isMap;
            view.World.Renderer.MapViewDetail = 1;
            view.Camera.IsOrthographic = true;
            view.Camera.OrthographicSize = view.Camera.OrthographicTargetSize = random.NextFloat(10, 90);
            view.Camera.UpdateProj = true;
            var place = NextPlace(random);
            view.Look(isMap ? place with { Z = 1000 } : place, isMap ? 0 : random.NextFloat(-3, 3), isMap ? -MathUtil.PiOverTwo : 0, SceneUpscaler.GetJitter(i));
            view.FindAll();
            hidden[isMap ? 1 : 0] += view.CountHidden($"View {i}, map {isMap}.");
        }
        output.WriteLine($"{hidden[0]} hidden, and {hidden[1]} on the map");
        Assert.True(hidden[1] > 20, $"{hidden[1]}");
        // few houses are in the way there, so this is something simple
        using var simple = new View(test, width: 83, height: 58);
        var (wall, _, _) = AddWall(test, simple);
        simple.Camera.IsOrthographic = true;
        simple.Camera.OrthographicSize = simple.Camera.OrthographicTargetSize = 30;
        for (var i = 0; i < 5; i++)
        {
            simple.World.Entities[i + 1].SetPosition(new Vector3(i * 0.4f - 0.8f, 80 + i * 3, 0)); // where the axis of the view goes through them, or nobody picks them
        }
        for (var i = 0; i < 8; i++)
        {
            simple.Camera.UpdateProj = true;
            simple.Look(new Vector3(i * 0.05f - 0.2f, 0, 0), 0, 0, SceneUpscaler.GetJitter(i));
            Assert.Equal(5, simple.CountHidden($"Behind a wall, {i}."));
        }
        wall.SetPosition(new Vector3(24.8f, 40, 0)); // and now they look out at the side
        Assert.Equal(0, simple.CountHidden("Next to a wall."));
        Assert.Equal(6, simple.Drawn);
    }

    /// <summary>Walls with a gap between them that is less than a pixel wide or a few, and a doorway to walk through.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, 1)]
    [AdapterData(TestAdapter.Nvidia, 4)]
    [AdapterData(TestAdapter.Amd, 1)]
    [AdapterData(TestAdapter.Amd, 4)]
    public void WhatShowsInAGapIsDrawn(TestAdapter adapter, int samples)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(4);
        using var view = new View(test, samples: samples, width: 90, height: 50);
        var wall = view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 1, solid: true), solid: true));
        var thing = view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 2, false, solid: true)));
        var right = view.Place(wall, new Vector3(10, 30, 0), 10);
        view.World.AddMap(null, view.Place(wall, new Vector3(-10, 30, 0), 10), right, view.Place(thing, new Vector3(0, 60, 0), 0.8f), view.Place(thing, new Vector3(12, 70, 1)), view.Place(thing, new Vector3(-14, 65, -1)));
        view.Look(Vector3.Zero);
        view.FindAll();
        var (all, some) = (0, 0);
        for (var i = 0; i < 90; i++)
        {
            var gap = i < 60 ? i * i * 0.0004f : 3; // a pixel is about half a unit wide there
            right.SetPosition(new Vector3(10 + gap, 30, 0));
            view.Look(i < 60 ? new Vector3(random.NextFloat(-0.1f, 0.1f), 0, random.NextFloat(-3, 3)) : new Vector3(1.5f, (i - 60) * 1.5f, 0), random.NextFloat(-0.02f, 0.02f), 0, SceneUpscaler.GetJitter(i));
            view.Compare($"Gap {gap}, frame {i}.");
            all += view.Hidden == 3 ? 1 : 0;
            some += view.Hidden is 1 or 2 ? 1 : 0;
        }
        output.WriteLine($"All were hidden in {all} frames, and some in {some}");
        Assert.True(all > 5 && some > 5, $"All were hidden in {all} frames, and some in {some}");
    }

    /// <summary>
    /// The two passes compute the place of a vertex with the same shader, but the driver compiles that once with a pixel shader
    /// and once without. Far from the origins of the map and of the mesh, another order of the sums would show.
    /// </summary>
    [Theory]
    [AdapterData(TestAdapter.Warp, 1)]
    [AdapterData(TestAdapter.Nvidia, 1)]
    [AdapterData(TestAdapter.Nvidia, 4)]
    [AdapterData(TestAdapter.Amd, 1)]
    [AdapterData(TestAdapter.Amd, 4)]
    public void FarFromAllOriginsBothPassesAgree(TestAdapter adapter, int samples)
    {
        const float Margin = 1e-5f; // as in GpuOcclusion.hlsli
        using var test = new TestDevice(adapter);
        var random = new Random(9);
        using var view = new View(test, samples: samples, width: 112, height: 80) { Allowed = Margin };
        Vector3 NextDirection() => Vector3.Normalize(GpuChoiceTests.NextPosition(random, 1, 1) + new Vector3(0, 0, 0.01f));
        var texture = TestModels.Texture(test.Device, 1, false, solid: true);
        // each size as basic and as terrain, and with a part that has a transform of its own
        var walls = new List<(Archetype Archetype, float Size, Vector3 Middle)>();
        foreach (var size in new[] { 1.5f, 20, 300 })
        {
            for (var i = 0; i < 4; i++)
            {
                var offset = NextDirection() * random.NextFloat(300, 900);
                var move = i < 2 ? Vector3.Zero : NextDirection() * random.NextFloat(100, 400);
                var geometry = TestModels.Box(test.Device, i % 2 == 0 ? VertexType.Default : TerrainType, shader: i % 2 == 0 ? 0 : TestMaterials.Shaders[ShaderFamily.Terrain][0], texture: texture, size: size, solid: true, offset: offset);
                if (i % 2 != 0)
                {
                    TestModels.SetTextures(geometry, (ShaderParamNames.TextureSampler_layer0, texture));
                }
                walls.Add((view.AddFarBox(geometry, size, offset, move), size, offset + move));
            }
        }
        var things = Enumerable.Range(0, 4).Select(i =>
        {
            var offset = i == 0 ? NextDirection() * 200 : Vector3.Zero;
            return (view.AddFarBox(TestModels.Box(test.Device, i < 3 ? VertexType.Default : TerrainType, shader: i < 3 ? 0 : TestMaterials.Shaders[ShaderFamily.Terrain][0], size: 1, solid: true, offset: offset), 1, offset, Vector3.Zero), offset);
        }).ToArray();
        YmapEntityDef Add(Archetype archetype) => view.World.Add(RendererRig.Place(archetype, new Vector3(view.World.Entities.Count, 0, 0), 50000));
        var (front, back) = (Add(walls[0].Archetype), Add(walls[1].Archetype));
        var small = Enumerable.Range(0, 24).Select(i => Add(things[i % 4].Item1)).ToArray();
        view.World.AddMap(null, [front, back, .. small]);
        var (hidden, close, drawn) = (0, 0, 0);
        var (same, all) = (0L, 0L);
        try
        {
            for (var i = 0; i < 48; i++)
            {
                // a wall in front of the camera, which may be turned, and another behind it
                var camera = new Vector3(random.NextFloat(5000, 8000) * (random.Next(2) * 2 - 1), random.NextFloat(3000, 8000) * (random.Next(2) * 2 - 1), random.NextFloat(-100, 1500));
                var (yaw, pitch) = (random.NextFloat(-3, 3), random.NextFloat(-1, 1));
                view.Look(camera, yaw, pitch, SceneUpscaler.GetJitter(i));
                var forward = view.Camera.ViewDirection;
                var axis = Vector3.Cross(Vector3.UnitY, forward);
                var facing = Quaternion.RotationAxis(Vector3.Normalize(axis), MathF.Atan2(axis.Length(), forward.Y));
                Assert.True((facing.Multiply(Vector3.UnitY) - forward).Length() < 1e-6f);
                var isClose = i % 2 == 0; // what is behind the wall touches it nearly, and all of the wall has the same depth
                var wall = walls[isClose ? 8 + i / 2 % 4 : random.Next(walls.Count)];
                var turn = isClose ? facing : facing * Quaternion.RotationAxis(NextDirection(), random.NextFloat(0, 0.7f));
                var scale = new Vector3(new Vector2(random.NextFloat(0.8f, 1.6f)), random.NextFloat(0.8f, 1.6f));
                var distance = wall.Size * random.NextFloat(1.3f, 2.2f);
                // where a point of a box is from the camera
                void Put(YmapEntityDef entity, Archetype archetype, Quaternion orientation, Vector3 size, Vector3 point, Vector3 place)
                {
                    entity.SetArchetype(archetype);
                    entity.SetScale(size);
                    entity.SetOrientation(orientation);
                    entity.SetPosition(camera + (place - orientation.Multiply(point * size)));
                }
                Put(front, wall.Archetype, turn, scale, wall.Middle - new Vector3(0, wall.Size, 0), forward * distance);
                var other = walls[(walls.FindIndex(item => item.Archetype == wall.Archetype) + 1) % 4 + 8];
                Put(back, other.Archetype, facing * Quaternion.RotationAxis(NextDirection(), 0.2f), new Vector3(3), other.Middle - new Vector3(0, other.Size, 0), forward * (distance * 3 + 900));
                for (var j = 0; j < small.Length; j++)
                {
                    var (archetype, middle) = things[j % 4];
                    var size = wall.Size * 0.05f;
                    var gap = distance * MathF.Pow(10, isClose ? random.NextFloat(-5.3f, -4.2f) : random.NextFloat(-5, -1));
                    var place = new Vector3(random.NextFloat(-0.5f, 0.5f) * wall.Size, gap, random.NextFloat(-0.35f, 0.35f) * wall.Size);
                    Put(small[j], archetype, turn, new Vector3(size), middle - new Vector3(0, 1, 0), forward * distance + turn.Multiply(place));
                }
                view.FindAll();
                var what = $"View {i}, wall of {wall.Size} at {distance}.";
                view.Compare(what); // the wall may not hide anything yet
                (same, all) = (same - view.SameSamples, all - view.Samples);
                view.Compare(what + " Second frame.");
                (same, all) = (same + view.SameSamples, all + view.Samples);
                Assert.Equal(26, view.Drawn + view.Hidden);
                Assert.True(view.Occluders > 0);
                hidden += view.Hidden;
                close += isClose ? view.Hidden : 0;
                drawn += view.Drawn;
            }
        }
        finally
        {
            output.WriteLine($"Of {view.Samples} samples {view.SameSamples} are the same ({same} of {all} in second frames), and {view.NearerSamples} are nearer without a pixel shader, by {view.Nearer} at most; the margin is {Margin}. {hidden} hidden, {close} of them right behind a wall, {drawn} drawn");
        }
        Assert.True(close > 50 && hidden > close + 50 && drawn > 200, $"{hidden} hidden, {close} of them right behind a wall, {drawn} drawn");
        Assert.True(same > all * 0.97, $"Only {same} of {all} samples show the surface that hides others.");
        Assert.True(view.Nearer <= Margin / 4, $"{view.Nearer} is close to the margin of {Margin}.");
    }

    /// <summary>The last draw wins where surfaces are in the same place, so the order must stay.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void SurfacesInTheSamePlaceStayInOrder(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(5);
        using var view = new View(test, samples: 4, width: 70, height: 50);
        var textures = TestMaterials.CreateTextures(test.Device, 6);
        var models = Enumerable.Range(0, 6).Select(i => view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, i, false, solid: true), solid: i > 1))).ToList();
        models.Add(view.AddModel(Terrain(test, TestModels.Texture(test.Device, 9, false, solid: true))));
        models.Add(view.AddModel(TestModels.Box(test.Device, shader: TestModels.Decal, bucket: 2, texture: textures[0])));
        models.Add(view.AddModel(Create(test, random, textures, ShaderFamily.Glass)));
        view.World.AddMap(null, [.. Enumerable.Range(0, 60).Select(i => // a few places with several boxes in each, and some behind them
            view.Place(models[random.Next(models.Count)], new Vector3(i % 5 * 5 - 10, i < 40 ? 20 : 40, i / 5 % 2 * 5 - 2.5f), i < 40 ? 2.5f : 1))]);
        for (var i = 0; i < 30; i++)
        {
            view.Look(new Vector3(i % 10 * 0.8f - 4, i / 10 * 3, 0), random.NextFloat(-0.2f, 0.2f), 0, SceneUpscaler.GetJitter(i));
            view.FindAll();
            view.Compare($"Frame {i}.");
        }
        Assert.True(view.HiddenInAll > 100, $"{view.HiddenInAll}");
    }

    /// <summary>Five small things behind a wall that covers the view.</summary>
    private static (YmapEntityDef Wall, YmapFile Map, Archetype Thing) AddWall(TestDevice test, View view)
    {
        var wall = view.Place(view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 1, solid: true), solid: true)), new Vector3(0, 40, 0), 25);
        var thing = view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 2, false)));
        var map = view.World.AddMap(null, wall);
        view.World.AddMap(null, [.. Enumerable.Range(0, 5).Select(i => view.Place(thing, new Vector3(i * 4 - 8, 80, 0)))]);
        view.Look(Vector3.Zero);
        view.FindAll();
        return (wall, map, thing);
    }

    /// <summary>Nothing is known in the first frame. In others, too much is, and it never leaves a hole.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatAppearsIsThereInTheSameFrame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var view = new View(test, width: 64, height: 48);
        var (wall, map, thing) = AddWall(test, view);
        view.Compare("The first frame.");
        Assert.Equal((6, 0, 0), (view.Drawn, view.Hidden, view.Occluders));
        view.Compare("The second frame.");
        Assert.Equal((1, 5, 1), (view.Drawn, view.Hidden, view.Occluders));

        void Check(string what, Action change, Action restore, int hidden = 0)
        {
            change();
            view.FindAll();
            view.Compare(what);
            Assert.True(view.Hidden == hidden, $"{what} {view.Hidden} are hidden.");
            restore();
            view.FindAll();
            Assert.True(view.CountHidden($"{what} Back again.") == 5, $"{what} {view.Hidden} are hidden again.");
        }
        var ymaps = view.World.Rig.Ymaps;
        var renderer = view.World.Renderer;
        var shaders = view.Rig.Shaders;
        var model = view.World.Models[0];
        var geometry = model.AllModels[0].Geometries[0];
        var house = wall.Archetype;
        Check("The wall has moved.", () => wall.SetPosition(new Vector3(0, 150, 0)), () => wall.SetPosition(new Vector3(0, 40, 0)));
        Check("The wall is small.", () => wall.SetScale(new Vector3(0.1f)), () => wall.SetScale(new Vector3(25)));
        Check("The wall has turned.", () => wall.SetOrientation(Quaternion.RotationAxis(Vector3.UnitZ, 3)), () => wall.SetOrientation(Quaternion.Identity), 5);
        Check("The map with the wall is gone.", () => ymaps.Remove(map._CMapData.name), () => ymaps.Add(map._CMapData.name, map));
        Check("The wall is hidden by a cutscene.", () => renderer.HideEntities = new() { [wall.EntityHash] = wall }, () => renderer.HideEntities.Clear());
        Check("The wall has another model.", () => wall.SetArchetype(thing), () => wall.SetArchetype(house), 0);
        Check("The mesh of the wall is off.", () => Switch(true), () => Switch(false));
        void Switch(bool off)
        {
            geometry.disableRendering = off;
            geometry.Changed();
        }
        Check("The CPU draws the wall.", () => renderer.SelectedDrawable = model.Key, () => renderer.SelectedDrawable = null);
        Check("The wall is out of the range of its level of detail.", () => SetDistance(10), () => SetDistance(1000));
        void SetDistance(float distance)
        {
            wall.LodDist = distance;
            wall.NotifyChanged();
        }
        Check("Wireframe.", () => shaders.wireframe = true, () => shaders.wireframe = false);
        foreach (var mode in Enum.GetValues<WorldRenderMode>().Skip(1))
        {
            Check($"{mode}.", () => shaders.RenderMode = mode, () => shaders.RenderMode = WorldRenderMode.Default);
        }
        Check("From behind.", () => view.Look(new Vector3(0, 120, 0), MathUtil.Pi), () => view.Look(Vector3.Zero));
        Check("From inside of the wall.", () => view.Look(new Vector3(0, 40, 0)), () => view.Look(Vector3.Zero));
        Check("Something in front.", () => SetThing(10), () => SetThing(80), 4);
        void SetThing(float y) => view.World.Entities[1].SetPosition(new Vector3(-8, y, 0));

        // another wall gets the rows of this one, but is somewhere else
        ymaps.Remove(map._CMapData.name);
        var other = view.Place(house!, new Vector3(90, 40, 0), 25);
        view.World.AddMap(null, other);
        view.Compare("Another wall.");
        Assert.Equal((5, 0), (view.Drawn, view.Hidden));
    }

    /// <summary>Files can be wrong about the size of what is in them.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void OnlyTheVerticesCount(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var view = new View(test, width: 64, height: 48);
        var (wall, _, thing) = AddWall(test, view);
        wall.SetScale(new Vector3(10));
        (thing.BBMin, thing.BBMax) = (new Vector3(-0.01f), new Vector3(0.01f));
        foreach (var x in new[] { 0f, 12, 26, 27, 28, 40 }) // the side of the wall is at a third of the distance
        {
            view.World.Entities[1].SetPosition(new Vector3(x, 80, 0));
            view.CountHidden($"At {x}.");
            Assert.Equal(x < 20 ? 5 : 4, view.Hidden);
        }
        view.World.Entities[1].SetPosition(new Vector3(0, 80, 0));
        Assert.Equal(5, view.CountHidden("All behind it."));
        // one that nobody knows the place of
        var geometry = view.World.Models[1].AllModels[0].Geometries[0];
        geometry.Bounds = null;
        geometry.Changed();
        view.FindAll();
        Assert.Equal(0, view.CountHidden("Without a box."));
    }

    /// <summary>Which materials something can hide behind, and which can be hidden.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void OnlySolidThingsHideOthers(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(6);
        using var view = new View(test, width: 64, height: 48);
        var textures = TestMaterials.CreateTextures(test.Device, 9);
        var holes = TestModels.Texture(test.Device, 1);
        var solid = TestModels.Texture(test.Device, 2, solid: true);
        var (wall, _, _) = AddWall(test, view);

        void Check(string what, bool hides, params RenderableGeometry[] geometries)
        {
            wall.SetArchetype(view.AddModel(geometries));
            view.FindAll();
            view.CountHidden(what);
            Assert.True((view.Hidden, view.Occluders > 0) == (hides ? 5 : 0, hides), $"{what} {view.Hidden} are hidden behind {view.Occluders}.");
        }
        RenderableGeometry Box(uint shader = 0, byte bucket = 0, RenderableTexture? texture = null) => TestModels.Box(test.Device, shader: shader, bucket: bucket, texture: texture);
        Check("Basic.", true, Box(texture: solid));
        Check("Basic, whose alpha does not count.", true, Box(texture: holes));
        Check("Basic, without a texture.", true, Box());
        foreach (byte bucket in new byte[] { 1, 2, 3, 4, 5, 6, 7 })
        {
            Check($"Basic, bucket {bucket}.", false, Box(bucket: bucket, texture: solid));
        }
        for (var i = 0; i < 5; i++)
        {
            Check($"Basic, any material, {i}.", true, Any(ShaderFamily.Basic, false));
            Check($"Basic, any material in the wind, {i}.", false, Any(ShaderFamily.Basic, true));
        }
        RenderableGeometry Any(ShaderFamily family, bool wind)
        {
            while (true)
            {
                var result = Create(test, random, textures, family, wind);
                if (result.DrawableGeom!.Shader!.DrawBucket == 0 && ShaderRenderBucket.GetFamily(result.DrawableGeom.Shader.FileName, 0) == family)
                {
                    return result;
                }
            }
        }
        foreach (var pass in GpuWorldTests.GetPasses().Where(pass => pass.Family is not (ShaderFamily.Basic or ShaderFamily.Terrain)))
        {
            Check($"{pass.Family}.", false, Create(test, random, textures, pass.Family));
        }
        Check("Terrain.", true, Terrain(test, solid, solid, solid, solid));
        Check("Terrain with one texture.", true, Terrain(test, solid));
        Check("Terrain without textures.", true, Terrain(test));
        for (var i = 0; i < 4; i++)
        {
            var layer = i;
            Check($"Terrain with holes in layer {i}.", false, Terrain(test, [.. Enumerable.Range(0, 4).Select(j => j == layer ? holes : solid)]));
        }
        Check("Only the CPU draws it.", false, Box(TestModels.Cable));

        // the texture of a wall changes
        var geometry = Terrain(test, solid);
        Check("Terrain that is solid at first.", true, geometry);
        geometry.RenderableTextures[0] = holes;
        geometry.Changed();
        view.Compare("Not any more.");
        Assert.Equal((0, 0), (view.Hidden, view.Occluders));

        // and the other way round
        wall.SetArchetype(view.World.Archetypes[0]);
        var thing = view.World.Entities[1];
        foreach (var pass in GpuWorldTests.GetPasses().Where(pass => pass.Family != ShaderFamily.Terrain))
        {
            foreach (var wind in new[] { false, true })
            {
                thing.SetArchetype(view.AddModel(Create(test, random, textures, pass.Family, wind)));
                view.FindAll();
                var hidden = view.CountHidden($"Behind it is {pass.Family}, wind {wind}.");
                Assert.True(hidden == (pass.Family == ShaderFamily.TreesLod ? 4 : 5), $"{pass.Family}, wind {wind}: {hidden} are hidden.");
            }
        }
    }

    /// <summary>
    /// Terrain with holes in its alpha is the only thing that others shine through although it is drawn before something
    /// solid. What it is blended with has to be there, also if something solid hides that later.
    /// </summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Amd, false)]
    [AdapterData(TestAdapter.Amd, true)]
    public void WhatShinesThroughTerrainIsDrawn(TestAdapter adapter, bool onCpu)
    {
        using var test = new TestDevice(adapter);
        using var view = new View(test, width: 64, height: 48);
        var solid = TestModels.Texture(test.Device, 1, false, solid: true);
        var far = view.AddModel(Terrain(test, solid));
        var near = view.AddModel(Terrain(test, TestModels.Texture(test.Device, 2)));
        var wall = view.AddModel(Terrain(test, TestModels.Texture(test.Device, 3, false, solid: true)));
        view.World.AddMap(null, view.Place(far, new Vector3(0, 60, 0), 5), view.Place(near, new Vector3(0, 20, 0), 3), view.Place(wall, new Vector3(0, 40, 0), 10));
        view.Look(Vector3.Zero);
        view.World.Models[1].HasAnims = onCpu;
        view.FindAll();
        view.CountHidden("With the terrain behind.");
        var all = view.Compare("Once more.");
        Assert.Equal((0, 2, onCpu ? 0 : 1), (view.Hidden, view.Occluders, view.Scene.TranslucentTerrain));
        // or nothing would have been shown by that
        view.World.Entities[0].SetPosition(new Vector3(0, -60, 0));
        Assert.False(all.SameAs(view.Compare("Without the terrain behind.")));
        // as soon as nothing of it is loaded, terrain is hidden again
        view.World.Entities[0].SetPosition(new Vector3(0, 60, 0));
        view.World.Entities[1].SetArchetype(null);
        Assert.Equal(onCpu ? 1 : 0, view.CountHidden("Without the one with holes."));
        view.World.Models[1].Unload();
        Assert.Equal(1, view.CountHidden("And it is unloaded."));
        Assert.Equal((1, 0), (view.Occluders, view.Scene.TranslucentTerrain));
    }

    /// <summary>Whatever is done to a world, and in every frame.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, 1)]
    [AdapterData(TestAdapter.Nvidia, 2)]
    [AdapterData(TestAdapter.Amd, 1)]
    [AdapterData(TestAdapter.Amd, 2)]
    public void EditsLeaveNoHole(TestAdapter adapter, int seed)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(seed);
        using var view = new View(test, seed == 1, seed == 1, width: 80, height: 60) { IsEdited = true };
        AddCity(test, view, random, 400, 6);
        foreach (var model in view.World.Models.Where(_ => random.Next(4) == 0))
        {
            (model.IsLoaded, model.LoadQueued) = (false, true);
        }
        var (place, yaw) = (NextPlace(random), 0f);
        for (var i = 0; i < 90; i++)
        {
            for (var j = random.Next(8); j > 0; j--)
            {
                GpuChoiceTests.Edit(view.World, random);
            }
            if (i % 30 == 29)
            {
                (place, yaw) = (NextPlace(random), random.NextFloat(-3, 3));
            }
            yaw += 0.03f;
            view.Look(place, yaw);
            view.FindAll();
            view.Compare($"Frame {i}.");
        }
        output.WriteLine($"{view.HiddenInAll} hidden");
        Assert.True(view.HiddenInAll > 200, $"{view.HiddenInAll}");
    }

    /// <summary>Each window has its own depth, which follows its size.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TwoWindowsOfAnySize(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(7);
        View[] views = [new(test, true, true, 1, 75, 43), new(test, false, false, 4, 40, 81)];
        try
        {
            foreach (var view in views)
            {
                AddCity(test, view, random, 200);
            }
            foreach (var (width, height) in new[] { (0, 0), (1, 1), (5, 3), (4, 129), (65, 9), (130, 67), (131, 33), (131, 90), (60, 90) })
            {
                foreach (var view in views)
                {
                    if (width > 0)
                    {
                        view.Rig.Resize(width, height);
                    }
                    view.Look(NextPlace(random), random.NextFloat(-3, 3));
                    view.FindAll();
                }
                for (var i = 0; i < 6; i++)
                {
                    var view = views[i % 2];
                    view.Compare($"{width} by {height}, frame {i}.");
                    var level = view.Choice.DepthLevels[0];
                    Assert.Equal(((view.Rig.Width + 3) / 4, (view.Rig.Height + 3) / 4), (level.Width, level.Height));
                }
            }
            Assert.True(views.All(view => view.HiddenInAll > 100), string.Join(", ", views.Select(view => view.HiddenInAll)));
        }
        finally
        {
            foreach (var view in views)
            {
                view.Dispose();
            }
        }
    }

    /// <summary>More of them than there is room for.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TooManyWalls(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var view = new View(test, width: 200, height: 120);
        var walls = Enumerable.Range(0, 3).Select(i => view.AddModel(TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, i, solid: true), solid: true))).ToArray();
        view.World.AddMap(null, [.. Enumerable.Range(0, 5000).Select(i => view.Place(walls[i % 3], new Vector3(i % 40 - 20, 25 + i / 40 * 0.1f, 0), 1.2f, 30))]);
        view.Look(Vector3.Zero);
        view.FindAll();
        view.Compare("The first frame.");
        Assert.InRange(view.Drawn, 4500, 5000);
        view.Compare("The second frame.");
        output.WriteLine($"{view.Occluders} walls hide {view.Hidden}");
        Assert.Equal(4096, view.Occluders);
        Assert.InRange(view.Hidden, 3000, 5000);
        view.Compare("The third frame.");
        Assert.InRange(view.Occluders, 1, 1000);
    }

    /// <summary>What was computed for the box of a mesh.</summary>
    /// <param name="Nearest">The greatest depth.</param>
    private readonly record struct ScreenBox(bool Known, double Left, double Top, double Right, double Bottom, double Nearest);

    /// <summary>As in GpuOcclusion.hlsli, but with more digits and without anything to spare.</summary>
    private static ScreenBox GetScreenBox(View view, int meshSlot, int entitySlot, bool wind = true)
    {
        var bounds = view.Scene.MeshBounds.Rows[meshSlot];
        var mesh = view.Scene.Meshes.Rows[meshSlot];
        var entity = view.Scene.Entities.Rows[entitySlot];
        double[] Turn(double x, double y, double z)
        {
            double[] u = [entity.Orientation.X, entity.Orientation.Y, entity.Orientation.Z];
            double[] v = [x, y, z];
            double s = entity.Orientation.W;
            var along = u.Zip(v).Sum(pair => pair.First * pair.Second);
            var square = u.Sum(value => value * value);
            return [.. Enumerable.Range(0, 3).Select(i => 2 * along * u[i] + (s * s - square) * v[i] + 2 * s * (u[(i + 1) % 3] * v[(i + 2) % 3] - u[(i + 2) % 3] * v[(i + 1) % 3]))];
        }
        var corners = new List<double[]>();
        for (var i = 0; i < 8; i++)
        {
            var (x, y, z) = (bounds.Centre.X + (double)bounds.Extent.X * ((i & 1) * 2 - 1), bounds.Centre.Y + (double)bounds.Extent.Y * ((i & 2) - 1), bounds.Centre.Z + (double)bounds.Extent.Z * ((i & 4) / 2 - 1));
            if (mesh.HasTransform != 0)
            {
                double Dot(Vector4 column) => x * column.X + y * column.Y + z * column.Z + column.W;
                (x, y, z) = (Dot(mesh.Column1), Dot(mesh.Column2), Dot(mesh.Column3));
            }
            var corner = Turn(x * entity.Scale.X, y * entity.Scale.Y, z * entity.Scale.Z);
            var origin = entity.Position - view.Camera.Position;
            corners.Add([corner[0] + origin.X, corner[1] + origin.Y, corner[2] + origin.Z]);
        }
        if (wind && (bounds.Wind != Vector4.Zero || bounds.Flutter > 0))
        {
            var force = view.Rig.Wind;
            var scale = (double)entity.Orientation.LengthSquared();
            var tree = bounds.Wind.W + bounds.Flutter > 0
                ? (2 * Math.Min(bounds.Wind.W, new Vector3(force.X, force.Y, force.Z).Length() * scale * bounds.Wind.Z) + 0.003 + bounds.Flutter) * scale : 0;
            double[] reach = [Math.Abs(force.X) * bounds.Wind.X + tree, Math.Abs(force.X) * bounds.Wind.X + tree, Math.Abs(force.Y) * bounds.Wind.Y + tree];
            var low = Enumerable.Range(0, 3).Select(i => corners.Min(corner => corner[i]) - reach[i]).ToArray();
            var high = Enumerable.Range(0, 3).Select(i => corners.Max(corner => corner[i]) + reach[i]).ToArray();
            corners = [.. Enumerable.Range(0, 8).Select(i => new[] { (i & 1) != 0 ? high[0] : low[0], (i & 2) != 0 ? high[1] : low[1], (i & 4) != 0 ? high[2] : low[2] })];
        }
        var matrix = view.Camera.ViewProjMatrix;
        var result = new ScreenBox(true, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue);
        foreach (var corner in corners)
        {
            double Column(int i) => corner[0] * matrix[0, i] + corner[1] * matrix[1, i] + corner[2] * matrix[2, i] + matrix[3, i];
            var (x, y, z, w) = (Column(0), Column(1), Column(2), Column(3));
            var (left, top) = ((x / w * 0.5 + 0.5) * view.Rig.Width, (0.5 - y / w * 0.5) * view.Rig.Height);
            result = new ScreenBox(result.Known && w > 0 && z <= w, Math.Min(result.Left, left), Math.Min(result.Top, top), Math.Max(result.Right, left), Math.Max(result.Bottom, top), Math.Max(result.Nearest, z / w));
        }
        return result;
    }

    /// <summary>The farthest depth of each cell, level by level, from the samples themselves.</summary>
    private static List<float[,]> GetPyramid(Picture depth, int width)
    {
        var samples = depth.Width / width;
        var level = new float[(depth.Height + 3) / 4, (width + 3) / 4];
        for (var y = 0; y < level.GetLength(0); y++)
        {
            for (var x = 0; x < level.GetLength(1); x++)
            {
                level[y, x] = 1;
            }
        }
        for (var i = 0; i < depth.Pixels.Length; i++)
        {
            ref var cell = ref level[i / depth.Width / 4, i % depth.Width % width / 4];
            cell = Math.Min(cell, depth.Pixels[i].X);
        }
        Assert.True(samples >= 1);
        var result = new List<float[,]> { level };
        while (level.Length > 1)
        {
            var finer = level;
            level = new float[(finer.GetLength(0) + 1) / 2, (finer.GetLength(1) + 1) / 2];
            for (var y = 0; y < level.GetLength(0); y++)
            {
                for (var x = 0; x < level.GetLength(1); x++)
                {
                    level[y, x] = Math.Min(Math.Min(finer[y * 2, x * 2], finer[Math.Min(y * 2 + 1, finer.GetLength(0) - 1), x * 2]),
                        Math.Min(finer[y * 2, Math.Min(x * 2 + 1, finer.GetLength(1) - 1)], finer[Math.Min(y * 2 + 1, finer.GetLength(0) - 1), Math.Min(x * 2 + 1, finer.GetLength(1) - 1)]));
                }
            }
            result.Add(level);
        }
        return result;
    }

    /// <param name="spare">Pixels around the box.</param>
    /// <param name="nearer">Part by which it is nearer than computed.</param>
    private static bool IsHidden(ScreenBox box, List<float[,]> pyramid, int width, int height, double spare, double nearer)
    {
        if (!box.Known)
        {
            return false;
        }
        var (left, top, right, bottom) = (box.Left - spare, box.Top - spare, box.Right + spare, box.Bottom + spare);
        if (right < 0 || bottom < 0 || left > width || top > height)
        {
            return true;
        }
        static int Clip(double value, int size) => (int)Math.Clamp(Math.Floor(value), 0, size - 1);
        var (x0, y0, x1, y1) = (Clip(left, width), Clip(top, height), Clip(right, width), Clip(bottom, height));
        var number = Enumerable.Range(0, pyramid.Count).First(i => i == pyramid.Count - 1 || ((x1 >> i + 2) - (x0 >> i + 2) <= 3 && (y1 >> i + 2) - (y0 >> i + 2) <= 3));
        var farthest = 1f;
        for (var y = y0 >> number + 2; y <= y1 >> number + 2; y++)
        {
            for (var x = x0 >> number + 2; x <= x1 >> number + 2; x++)
            {
                farthest = Math.Min(farthest, pyramid[number][y, x]);
            }
        }
        return box.Nearest + Math.Abs(box.Nearest) * nearer < farthest;
    }

    /// <summary>The GPU decides the same as the CPU, for each mesh.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, 1, 96, 64)]
    [AdapterData(TestAdapter.Nvidia, 4, 77, 129)]
    [AdapterData(TestAdapter.Amd, 1, 96, 64)]
    [AdapterData(TestAdapter.Amd, 4, 77, 129)]
    public void TheBoxTestIsThatOfTheCpu(TestAdapter adapter, int samples, int width, int height)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(width);
        using var view = new View(test, true, false, samples, width, height);
        AddCity(test, view, random, 400);
        var (hidden, drawn, unsure, always, behind) = (0, 0, 0, 0, 0);
        for (var i = 0; i < 24; i++)
        {
            if (i % 2 == 0)
            {
                view.Look(NextPlace(random), random.NextFloat(-3, 3), random.NextFloat(-0.2f, 0.2f), SceneUpscaler.GetJitter(i));
            }
            view.FindAll();
            view.World.Rig.DrawOnly();
            var visible = view.ReadDraws();
            var pyramid = GetPyramid(view.Rig.ReadOcclusionDepth(), width);
            Assert.Equal(pyramid.SelectMany(level => level.Cast<float>()), test.Read<float>(view.Choice.Pyramid!, pyramid.Sum(level => level.Length)));
            view.Choice.DrawsHidden = true;
            view.World.Rig.DrawOnly();
            view.Choice.DrawsHidden = false;
            foreach (var (mesh, entity) in view.ReadDraws())
            {
                var actual = !visible.Contains((mesh, entity));
                if ((view.Scene.MeshBounds.Rows[mesh].Flags & BoundsFlags.Unknown) != 0)
                {
                    Assert.False(actual);
                    always++;
                    continue;
                }
                var box = GetScreenBox(view, mesh, entity);
                var answers = new[] { 0.98, 1.02 }.SelectMany(spare => new[] { 0.8e-5, 1.2e-5 }.Select(nearer => IsHidden(box, pyramid, width, height, spare, nearer))).Distinct().ToArray();
                if (answers.Length > 1)
                {
                    unsure++;
                    continue;
                }
                Assert.True(answers[0] == actual, $"View {i}, mesh {mesh} of entity {entity}: hidden {actual} on the GPU and {answers[0]} on the CPU, {box}.");
                (hidden, drawn) = actual ? (hidden + 1, drawn) : (hidden, drawn + 1);
                behind += actual && box.Right > 0 && box.Bottom > 0 && box.Left < width && box.Top < height ? 1 : 0;
            }
        }
        var result = $"{hidden} hidden, {behind} of them within the view, {drawn} drawn, {always} always drawn, {unsure} too close to tell";
        output.WriteLine(result);
        Assert.True(behind > 500 && drawn > 1000 && always > 20 && unsure < (hidden + drawn) / 50, result);
    }

    /// <summary>Nothing is drawn outside of its box, or nearer, however it is turned and whatever the wind does.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatMovesStaysInItsBox(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(8);
        using var view = new View(test, true, false, 1, 128, 128);
        var textures = Enumerable.Range(0, 4).Select(i => TestModels.Texture(test.Device, i, false, solid: true)).ToArray();
        var models = new List<Archetype>();
        var passes = GpuWorldTests.GetPasses().Where(pass => pass.Family != ShaderFamily.TreesLod).ToArray();
        for (var i = 0; i < 90; i++)
        {
            var pass = passes[i % 3 == 0 ? random.Next(passes.Length) : i % 3 == 1 ? Array.FindIndex(passes, pass => pass.Family == ShaderFamily.Trees) : 0];
            var geometry = Create(test, random, textures, pass.Family, true);
            var model = TestModels.Create(test.Device, geometry);
            if (random.Next(2) == 0)
            {
                model.HasTransforms = model.HDModels[0].UseTransform = true;
                model.HDModels[0].Transform = Matrix.RotationZ(random.NextSingle()) * Matrix.Scaling(random.NextFloat(0.5f, 1.5f)) * Matrix.Translation(random.NextFloat(-1, 1), 0, random.NextFloat(-1, 1));
            }
            models.Add(view.World.AddModel(model));
        }
        var thing = view.Place(models[0], new Vector3(0, 12, 0));
        view.World.AddMap(null, thing);
        view.Look(Vector3.Zero);
        view.FindAll();
        var (empty, further) = (0, 0);
        for (var i = 0; i < models.Count * 2; i++)
        {
            thing.SetArchetype(models[i % models.Count]);
            thing.SetOrientation(Quaternion.RotationYawPitchRoll(random.NextFloat(0, 6), random.NextFloat(0, 6), random.NextFloat(0, 6)));
            thing.SetScale(new Vector3(new Vector2(random.NextFloat(0.5f, 1.5f)), random.NextFloat(0.5f, 1.5f)));
            var strength = i % 2 == 0 ? 1 : 6;
            view.Rig.Wind = new Vector4(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 3)) * strength;
            view.Rig.Time = random.NextFloat(0, 100);
            view.World.Rig.DrawOnly();
            var (mesh, entity) = Assert.Single(view.ReadDraws());
            var box = GetScreenBox(view, mesh, entity);
            var still = GetScreenBox(view, mesh, entity, false);
            var depth = view.Rig.ReadDepth();
            var any = false;
            for (var j = 0; j < depth.Pixels.Length; j++)
            {
                if (depth.Pixels[j].X == 0)
                {
                    continue;
                }
                any = true;
                var (x, y) = (j % 128 + 0.5, j / 128 + 0.5);
                static bool IsIn(ScreenBox box, double x, double y, double depth) => x >= box.Left - 0.01 && x <= box.Right + 0.01 && y >= box.Top - 0.01 && y <= box.Bottom + 0.01 && depth <= box.Nearest * 1.000003;
                Assert.True(!box.Known || IsIn(box, x, y, depth.Pixels[j].X), $"Picture {i}: something at {x}, {y}, {depth.Pixels[j].X} is not in {box}.");
                further += IsIn(still, x, y, depth.Pixels[j].X) ? 0 : 1;
            }
            empty += any ? 0 : 1;
        }
        output.WriteLine($"{empty} pictures are empty, and the wind blew {further} pixels out of the box of the vertices");
        Assert.True(empty < models.Count / 2 && further > 200, $"{empty} pictures are empty, and the wind blew {further} pixels out of the box of the vertices");
    }

    [Fact]
    public void TheBoxIsThatOfTheVertices()
    {
        static byte[] GetBytes(params float[] numbers) => [.. numbers.SelectMany(BitConverter.GetBytes)];
        byte[] vertices = [.. GetBytes(1, 2, 3, 0, 0, 2), .. GetBytes(-4, 5, 0.5f, 1, 0, 0)];
        ushort[] indices = [0, 1, 1];
        var expected = new VertexBounds(new Vector3(-4, 2, 0.5f), new Vector3(1, 5, 3), 2);
        Assert.Equal(expected, VertexBounds.Get(vertices, 24, indices, false));
        Assert.Equal(expected with { Normal = MathF.Sqrt(3) }, VertexBounds.Get(vertices, 24, indices, true));
        Assert.Null(VertexBounds.Get(vertices, 24, [0, 1, 2], false)); // past the end
        Assert.Null(VertexBounds.Get(vertices, 20, [0], false)); // no room for a normal
        Assert.NotNull(VertexBounds.Get(vertices, 20, [0], true));
        Assert.Null(VertexBounds.Get([], 24, [0], false));
        foreach (var wrong in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            for (var i = 0; i < 3; i++)
            {
                var broken = (byte[])vertices.Clone();
                BitConverter.TryWriteBytes(broken.AsSpan(24 + i * 4), wrong);
                Assert.Null(VertexBounds.Get(broken, 24, indices, false));
            }
        }
    }

    /// <summary>Whatever the file says about the size of the model.</summary>
    [Fact]
    public void TheLoaderFindsTheBoxAndTheHoles()
    {
        using var test = new TestDevice(TestAdapter.Warp); // no more than a place for the data
        byte[] vertices = [.. new float[] { 1, 2, 3, 0, 0, 1, -4, 5, 0.5f, 0, 0, 1 }.SelectMany(BitConverter.GetBytes)];
        var geometry = new RenderableGeometry
        {
            DrawableGeom = new grmGeometryQB { VertexData = new VertexData { Data = vertices }, IndexBuffer = new grcIndexBuffer { Indices = [0, 1, 1] } },
            VertexStride = 24,
        };
        geometry.Load(test.Device);
        Assert.Equal(new VertexBounds(new Vector3(-4, 2, 0.5f), new Vector3(1, 5, 3), 1), geometry.Bounds);
        geometry.Unload();

        RenderableTexture Load(params ulong[] blocks)
        {
            var result = new RenderableTexture();
            result.Init(new Texture { Width = 8, Height = 4, Levels = 2, Format = TextureFormat.D3DFMT_DXT1, Data = new TextureData { FullData = System.Runtime.InteropServices.MemoryMarshal.AsBytes(blocks.AsSpan()).ToArray() } });
            result.Load(test.Device);
            Assert.NotNull(result.ShaderResourceView);
            return result;
        }
        const ulong Opaque = 0xFFFFFFFF_0000_0001;
        var solid = Load(Opaque, Opaque, Opaque);
        var holes = Load(Opaque, Opaque, 0xFFFFFFFF_0001_0000); // only in the second level
        Assert.True(solid.IsSolid);
        Assert.False(holes.IsSolid);
        solid.Unload();
        holes.Unload();
    }

    [Fact]
    public void ATextureIsOnlySolidIfNothingOfItIsTransparent()
    {
        static bool IsSolid(Format format, params ulong[] blocks) => TextureFormats.IsSolid(format, System.Runtime.InteropServices.MemoryMarshal.AsBytes(blocks.AsSpan()));
        const ulong Opaque = 0xFFFFFFFF_0000_0001; // the first colour is greater
        const ulong Three = 0xAAAAAAAA_0001_0000; // three colours and a hole, which nobody chooses
        const ulong Hole = 0xAAEAAAAA_0001_0000;
        Assert.True(IsSolid(Format.BC1_UNorm, Opaque, Three));
        Assert.False(IsSolid(Format.BC1_UNorm, Opaque, Hole));
        Assert.False(IsSolid(Format.BC1_UNorm, 0xC0000000_0000_0000));
        Assert.True(IsSolid(Format.BC3_UNorm, 0xFF, Hole, 0x00FF, Opaque));
        Assert.False(IsSolid(Format.BC3_UNorm, 0xFF, Opaque, 0xFE, Opaque));
        Assert.False(IsSolid(Format.BC3_UNorm, 0x10000 | 0xFF, Opaque));
        Assert.True(IsSolid(Format.BC5_UNorm, 0, 0));
        Assert.False(IsSolid(Format.R8G8B8A8_UNorm, ulong.MaxValue));
        Assert.False(IsSolid(Format.BC7_UNorm, ulong.MaxValue, ulong.MaxValue));
    }
}
