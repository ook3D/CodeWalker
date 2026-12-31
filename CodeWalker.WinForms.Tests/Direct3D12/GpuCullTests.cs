using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;
using Vector4 = SharpDX.Vector4;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Grass and lights that cannot be seen are not drawn, and nobody can see that.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuCullTests(ITestOutputHelper output)
{
    /// <summary>What is left of the grass and the LOD lights in a frame, by job, as numbers of the instances.</summary>
    private sealed record Seen(int[][] Grass, int[][] Lights)
    {
        public int All => Grass.Concat(Lights).Sum(job => job.Length);
    }

    private static GpuCuller Culler(WorldRig rig) => rig.Shaders.GpuScene!.Culler;

    private static Seen ReadSeen(TestDevice test, WorldRig rig)
    {
        var culler = Culler(rig);
        if (culler.Jobs.Count == 0)
        {
            return new Seen([], []);
        }
        var arguments = test.Read<int>(culler.Arguments!, culler.Draws.Count * 5);
        var counts = new int[culler.Jobs.Count];
        for (var i = 0; i < culler.Draws.Count; i++)
        {
            var draw = culler.Draws[i];
            Assert.Equal([draw.IndexCount, 0, 0, 0], new[] { arguments[i * 5], arguments[i * 5 + 2], arguments[i * 5 + 3], arguments[i * 5 + 4] });
            counts[draw.Job] = arguments[i * 5 + 1];
        }
        for (var i = 0; i < culler.Draws.Count; i++)
        {
            Assert.Equal(counts[culler.Draws[i].Job], arguments[i * 5 + 1]);
        }
        var grass = new int[rig.Grass.Count][];
        var list = culler.List == null ? [] : test.Read<int>(culler.List, culler.List.Description.SizeInBytes / sizeof(int));
        for (var i = 0; i < grass.Length; i++)
        {
            grass[i] = list.AsSpan(culler.GetGrassStart(i), counts[i]).ToArray();
        }
        var lights = new List<int[]>();
        var seen = rig.LodLights.Count == 0 ? [] : test.Read<RenderableLODLights.LODLight>(culler.SeenLights!, culler.SeenLights!.Description.SizeInBytes / 80);
        foreach (var group in rig.LodLights.SelectMany(item => item.Groups))
        {
            var job = culler.Draws[culler.GetLightDraw(group)].Job;
            var count = counts[job];
            var copies = seen.AsSpan((culler.Jobs[job].FirstGroup - culler.Jobs.First(row => row.Kind != 0).FirstGroup) * GpuCuller.GroupSize, count);
            var numbers = new int[count];
            var next = 0;
            for (var j = 0; j < count; j++) // each is one of those after the one before, which also is what the order has to be
            {
                while (!Equals(group.Lights[next], copies[j]))
                {
                    next++;
                }
                numbers[j] = next++;
            }
            lights.Add(numbers);
        }
        return new Seen(grass, [.. lights]);
    }

    /// <param name="hidden">Also what cannot be seen, as if nobody had looked.</param>
    private static void DrawHidden(WorldRig rig, bool hidden)
    {
        if (rig.Shaders.GpuScene != null)
        {
            Culler(rig).DrawsHidden = hidden;
        }
        if (rig.Shaders.DefScene != null)
        {
            rig.Shaders.DefScene.DrawsHidden = hidden;
        }
    }

    private static int CountAll(WorldRig rig) => rig.Grass.Sum(batch => batch.Batch.InstanceCount) + rig.LodLights.SelectMany(item => item.Groups).Sum(group => group.Lights.Length);

    /// <summary>Somewhere in the scene, or in the volume of a light.</summary>
    private static Vector3 NextCamera(Random random, WorldRig rig, Vector3 origin)
    {
        var lights = rig.LodLights.SelectMany(item => item.Groups).SelectMany(group => group.Lights).ToArray();
        if (lights.Length == 0 || random.Next(3) > 0)
        {
            return origin + DetailScene.NextPlace(random, 5) + Vector3.UnitZ;
        }
        var light = lights[random.Next(lights.Length)];
        return light.Position + light.Direction * light.Falloff * random.NextFloat(0, 0.9f);
    }

    [Theory]
    [AdapterData(TestAdapter.Warp, 1, true, 0f, 8)] // for the first run of a new shader
    [AdapterData(TestAdapter.Warp, 4, true, 5000f, 8)]
    [AdapterData(TestAdapter.Nvidia, 1, true, 0f, 40)]
    [AdapterData(TestAdapter.Nvidia, 4, true, 5000f, 30)]
    [AdapterData(TestAdapter.Nvidia, 1, false, 3000f, 30)]
    [AdapterData(TestAdapter.Amd, 1, true, 0f, 40)]
    [AdapterData(TestAdapter.Amd, 4, true, 5000f, 30)]
    [AdapterData(TestAdapter.Amd, 1, false, 3000f, 30)]
    public void GrassAndLightsLookTheSame(TestAdapter adapter, int samples, bool deferred, float place, int views)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(samples + views);
        var origin = new Vector3(place, place * 1.4f, place * 0.01f); // of a map that is 8000 units wide
        using var actual = new WorldRig(test, true, deferred, shadows: false, samples: samples, width: 120, height: 72);
        using var old = new WorldRig(test, false, deferred, shadows: false, samples: samples, width: 120, height: 72);
        var solids = DetailScene.CreateSolids(test, random, origin);
        DetailScene.AddDetails(test, random, actual, origin);
        old.Grass.AddRange(actual.Grass);
        old.LodLights.AddRange(actual.LodLights);
        old.Lights.AddRange(actual.Lights);
        DrawHidden(old, true);
        var (seen, all) = (0, 0);
        var (lights, allLights) = (0, 0); // of models
        var changes = new int[3]; // of the picture without grass, LOD lights or lights of models
        for (var i = 0; i < views; i++)
        {
            var what = $"View {i}.";
            if (i == views / 2)
            {
                actual.Resize(77, 91);
                old.Resize(77, 91);
            }
            var kind = i % 8; // a map, no perspective, or a view from somewhere
            var position = NextCamera(random, actual, origin);
            var (yaw, pitch, size, jitter) = (random.NextFloat(-3, 3), random.NextFloat(-0.7f, 0.3f), random.NextFloat(4, 40), i % 2 == 0 ? default : SceneUpscaler.GetJitter(i));
            var wind = new Vector4(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 3));
            var hour = random.NextFloat(0, 24);
            foreach (var rig in new[] { actual, old })
            {
                (rig.Wind, rig.Hour) = (wind, hour);
                rig.Camera.IsMapView = kind == 6;
                rig.Camera.IsOrthographic = kind >= 6;
                rig.Camera.OrthographicSize = rig.Camera.OrthographicTargetSize = size;
                rig.Camera.UpdateProj = true;
                rig.Look(kind == 6 ? position with { Z = 1000 } : position, kind == 6 ? 0 : yaw, kind == 6 ? -MathUtil.PiOverTwo : pitch, jitter);
            }
            old.Draw(solids);
            var expected = DetailScene.Read(old);
            old.Present();
            if (i % 4 == 1)
            {
                (int Kind, Action Take, Action Return)[] parts =
                [
                    (0, old.Grass.Clear, () => old.Grass.AddRange(actual.Grass)),
                    (1, old.LodLights.Clear, () => old.LodLights.AddRange(actual.LodLights)),
                    (2, old.Lights.Clear, () => old.Lights.AddRange(actual.Lights)),
                ];
                foreach (var (part, take, giveBack) in parts)
                {
                    take();
                    old.Draw(solids);
                    changes[part] += DetailScene.Read(old).Zip(expected).Any(pair => !pair.First.SameAs(pair.Second)) ? 1 : 0;
                    old.Present();
                    giveBack();
                }
            }

            actual.Draw(solids);
            var picture = DetailScene.Read(actual);
            (seen, all) = (seen + ReadSeen(test, actual).All, all + CountAll(actual));
            (lights, allLights) = (lights + (actual.Shaders.DefScene?.DrawnLights ?? 0), allLights + (old.Shaders.DefScene?.DrawnLights ?? 0));
            actual.Present();
            DetailScene.AssertSame(expected, picture, what);

            DrawHidden(actual, true);
            actual.Draw(solids);
            DetailScene.AssertSame(picture, DetailScene.Read(actual), what + " With all.");
            Assert.All(ReadSeen(test, actual).Grass.Zip(actual.Grass), pair => Assert.Equal(Enumerable.Range(0, pair.Second.Batch.InstanceCount), pair.First));
            DrawHidden(actual, false);
            actual.Present();
            Assert.Empty(actual.Failures);
        }
        output.WriteLine($"{seen} of {all} were drawn, and {lights} of {allLights} lights of models. {string.Join(", ", changes)} pictures are different without one of the three");
        Assert.All(changes, (count, i) => Assert.True(count >= views / 8 || (i > 0 && !deferred), $"{count} are different without {i}."));
        Assert.InRange(seen, all / 50, all / 2);
        Assert.InRange(lights, allLights / 50, allLights / 2);
    }

    /// <summary>What does not fit is drawn as before, and it may fit again in the next frame.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ThereCanBeMoreThanFits(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(6);
        using var rig = new WorldRig(test, true, shadows: false, width: 96, height: 64);
        var solids = DetailScene.CreateSolids(test, random, Vector3.Zero);
        DetailScene.AddDetails(test, random, rig, Vector3.Zero, 3, 1, 5);
        rig.Grass.Insert(1, DetailScene.CreateGrass(test, random, new Vector3(0, 20, 0), 40000, VertexType.PNCCT, 2)); // more than the buffers had room for
        rig.Look(new Vector3(0, -20, 3));
        rig.Draw(solids); // there is nobody who could have a limit before that
        rig.Present();
        var jobs = new List<int>();
        Picture[]? expected = null;
        foreach (var limit in new[] { GpuCuller.MaximumGroups, 0, 2, 20, 630, 12, GpuCuller.MaximumGroups })
        {
            for (var i = 0; i < 3; i++) // without waiting for the frame before
            {
                Culler(rig).GroupLimit = i == 1 ? limit / 2 : limit;
                rig.Draw(solids);
                rig.Present();
            }
            Culler(rig).GroupLimit = limit;
            rig.Draw(solids);
            jobs.Add(Culler(rig).Jobs.Count);
            var picture = DetailScene.Read(rig);
            expected ??= picture;
            DetailScene.AssertSame(expected, picture, $"With room for {limit}.");
            rig.Present();
        }
        Assert.Empty(rig.Failures);
        Assert.Equal((7, 0, 7), (jobs[0], jobs[1], jobs[^1]));
        Assert.All(jobs[2..^1], count => Assert.InRange(count, 1, 6));
    }

    private static readonly double[] Spare = [0.98, 1.02];

    /// <summary>Whether a box is outside of the view or behind something, or null if that is too close to tell.</summary>
    private static bool? IsCulled(GpuOcclusionTests.View view, List<float[,]>? pyramid, Vector3 centre, Vector3 x, Vector3 y, Vector3 z, float? radius)
    {
        var m = view.Camera.ViewProjMatrix;
        var unsure = false;
        (double X, double Y, double Z, double W)[] planes =
        [
            (m.M14 + (double)m.M11, m.M24 + (double)m.M21, m.M34 + (double)m.M31, m.M44 + (double)m.M41),
            (m.M14 - (double)m.M11, m.M24 - (double)m.M21, m.M34 - (double)m.M31, m.M44 - (double)m.M41),
            (m.M14 + (double)m.M12, m.M24 + (double)m.M22, m.M34 + (double)m.M32, m.M44 + (double)m.M42),
            (m.M14 - (double)m.M12, m.M24 - (double)m.M22, m.M34 - (double)m.M32, m.M44 - (double)m.M42),
            (m.M14 - (double)m.M13, m.M24 - (double)m.M23, m.M34 - (double)m.M33, m.M44 - (double)m.M43),
        ];
        foreach (var plane in planes)
        {
            double Along(Vector3 value) => plane.X * value.X + plane.Y * value.Y + plane.Z * value.Z;
            var length = Math.Sqrt(plane.X * plane.X + plane.Y * plane.Y + plane.Z * plane.Z);
            var reach = radius ?? (Math.Abs(Along(x)) + Math.Abs(Along(y)) + Math.Abs(Along(z))) / length;
            var inside = (Along(centre) + plane.W) / length + reach;
            if (Math.Abs(inside) < 1e-5 * (centre.Length() + reach))
            {
                unsure = true;
            }
            else if (inside < 0)
            {
                return true;
            }
        }
        if (pyramid != null)
        {
            var corners = Enumerable.Range(0, 8).Select(i =>
            {
                var corner = centre + x * ((i & 1) * 2 - 1) + y * ((i & 2) - 1) + z * ((i & 4) / 2 - 1);
                return new double[] { corner.X, corner.Y, corner.Z };
            }).ToList();
            var box = GpuOcclusionTests.GetScreenBox(view, corners);
            var answers = Spare.SelectMany(spare => new[] { 0.8e-5, 1.2e-5 }.Select(nearer => GpuOcclusionTests.IsHidden(box, pyramid, view.Rig.Width, view.Rig.Height, spare, nearer))).Distinct().ToArray();
            return answers.Length > 1 || unsure ? null : answers[0];
        }
        return unsure ? null : false;
    }

    /// <summary>As in GpuCullGrassCS.hlsl.</summary>
    private static (Vector3 Centre, float Reach) GetSphere(in RenderableInstanceBatchInst grass, int number, Vector3 camera, Vector4 wind)
    {
        var batch = grass.Batch;
        var instance = batch.GrassInstanceData[number];
        var range = batch.Key.Batch.ScaleRange;
        var centre = new Vector3(instance.Position.u0, instance.Position.u1, instance.Position.u2) * (batch.AABBMax - batch.AABBMin) / 65535 + batch.AABBMin - camera;
        var bounds = grass.Renderable.HDModels[0].Geometries.Select(geometry => geometry.Bounds!);
        var mesh = bounds.Max(item => new Vector3(Math.Max(-item.Min.X, item.Max.X), Math.Max(-item.Min.Y, item.Max.Y), Math.Max(-item.Min.Z, item.Max.Z)).Length());
        var size = mesh * (range.X + (range.Y - range.X) * instance.Scale / 255f + range.Y * range.Z);
        var tilt = new Vector2(instance.NormalX * 0.0078431373f - 1, instance.NormalY * 0.0078431373f - 1).Length();
        var reach = size * (1.001f + Math.Min(tilt, 1) + (1 + Math.Abs(wind.W)) * Math.Abs(wind.Z) * new Vector2(wind.X, wind.Y).Length()) + 0.5f;
        return (centre, reach + 0.01f + centre.Length() * 1e-5f + reach * 0.001f);
    }

    /// <summary>The lists have what the CPU would draw, in the old order, also with houses in front of it.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, 1, 0f)]
    [AdapterData(TestAdapter.Nvidia, 4, 4000f)]
    [AdapterData(TestAdapter.Amd, 1, 0f)]
    [AdapterData(TestAdapter.Amd, 4, 4000f)]
    public void TheListsAreThoseOfTheCpu(TestAdapter adapter, int samples, float place)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(samples);
        using var view = new GpuOcclusionTests.View(test, true, true, samples, 110, 70);
        var origin = new Vector3(place, -place, 0);
        var textures = Enumerable.Range(0, 3).Select(i => TestModels.Texture(test.Device, i, solid: true)).ToArray();
        var houses = textures.Select(texture => view.AddModel(TestModels.Box(test.Device, texture: texture, solid: true))).ToArray();
        var entities = new List<YmapEntityDef> { view.Place(houses[0], origin - new Vector3(0, 0, 1), 90, 1) };
        for (var i = 0; i < 49; i++)
        {
            entities.Add(view.Place(houses[i % 3], origin + new Vector3(i % 7 * 16 - 48, i / 7 * 16 - 48, 4), random.NextFloat(3, 6), 5));
        }
        view.World.AddMap(null, [.. entities]);
        DetailScene.AddDetails(test, random, view.Rig, origin);
        view.World.Rig.DrawOnly();
        var (inView, behind, drawn, unsure) = (0, 0, 0, 0);
        for (var i = 0; i < 30; i++)
        {
            if (i % 3 > 0) // some see for the first time what is in front, and others know it from before
            {
                view.Rig.Wind = new Vector4(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 3));
                view.Rig.Hour = random.Next(24);
                view.Look(origin + GpuOcclusionTests.NextPlace(random), random.NextFloat(-3, 3), random.NextFloat(-0.2f, 0.2f), SceneUpscaler.GetJitter(i));
            }
            view.World.Renderer.PicksOnCpu = i % 5 == 4; // then nobody looks what is in front, and what was known is over
            view.FindAll();
            view.World.Rig.DrawOnly();
            Assert.Empty(view.Rig.Failures);
            Assert.Equal(i % 5 != 4, view.Choice.HasPyramid);
            var picture = DetailScene.Read(view.Rig);
            var seen = ReadSeen(test, view.Rig);
            var pyramid = view.Choice.HasPyramid ? GpuOcclusionTests.GetPyramid(view.Rig.ReadOcclusionDepth(), view.Rig.Width) : null;

            DrawHidden(view.Rig, true);
            view.Choice.DrawsHidden = true;
            view.World.Rig.DrawOnly();
            DetailScene.AssertSame(picture, DetailScene.Read(view.Rig), $"View {i}, with all.");
            DrawHidden(view.Rig, false);
            view.Choice.DrawsHidden = false;

            void Check(string what, int[] numbers, int count, Func<int, (Vector3, Vector3, Vector3, Vector3, float?)?> getVolume)
            {
                Assert.True(numbers.Zip(numbers.Skip(1)).All(pair => pair.First < pair.Second), $"View {i}, {what}: not in order.");
                var set = numbers.ToHashSet();
                for (var number = 0; number < count; number++)
                {
                    var isDrawn = set.Contains(number);
                    if (getVolume(number) is not var (centre, x, y, z, radius))
                    {
                        Assert.False(isDrawn);
                        continue;
                    }
                    var isOut = IsCulled(view, null, centre, x, y, z, radius);
                    var isCulled = isOut == true ? true : IsCulled(view, pyramid, centre, x, y, z, radius);
                    if (isCulled == null)
                    {
                        unsure++;
                        continue;
                    }
                    Assert.True(isCulled != isDrawn, $"View {i}, {what}, number {number} at {centre}: drawn {isDrawn}.");
                    drawn += isDrawn ? 1 : 0;
                    inView += isOut == false ? 1 : 0;
                    behind += isOut == false && !isDrawn ? 1 : 0;
                }
            }
            for (var j = 0; j < view.Rig.Grass.Count; j++)
            {
                var grass = view.Rig.Grass[j];
                Check($"grass {j}", seen.Grass[j], grass.Batch.InstanceCount, number =>
                {
                    var (centre, reach) = GetSphere(grass, number, view.Camera.Position, view.Rig.Wind);
                    return (centre, new Vector3(reach, 0, 0), new Vector3(0, reach, 0), new Vector3(0, 0, reach), reach);
                });
            }
            var groups = view.Rig.LodLights.SelectMany(item => item.Groups).ToArray();
            for (var j = 0; j < groups.Length; j++)
            {
                var group = groups[j];
                Check($"{group.Type} lights {j}", seen.Lights[j], group.Lights.Length, number =>
                {
                    var light = group.Lights[number];
                    var volume = GetVolume(group.Type, light, view.Camera.Position);
                    return (light.TimeAndStateFlags >> (int)view.Rig.Hour & 1) == 0 ? null : (volume.Centre, volume.X, volume.Y, volume.Z, null);
                });
            }
        }
        var result = $"{drawn} drawn, {inView} in the view and {behind} of them behind something, {unsure} too close to tell";
        output.WriteLine(result);
        Assert.True(drawn > 2000 && behind > 1000 && unsure < (drawn + behind) / 50, result);
    }

    private static LightVolume GetVolume(LightType type, in RenderableLODLights.LODLight light, Vector3 camera)
    {
        static Vector3 Cut(Vector4 value) => new(value.X, value.Y, value.Z);
        return new LightVolume(type, light.Position - camera, light.Direction, Cut(light.TangentX), Cut(light.TangentY), light.Falloff, light.OuterAngleOrCapExt);
    }

    /// <summary>A light whose numbers are broken is left to the shader that draws it, as before.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatIsNotANumberCountsAsInView(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(3);
        using var rig = new WorldRig(test, true, shadows: false, width: 64, height: 64);
        foreach (var type in DetailScene.LightTypes)
        {
            var lights = Enumerable.Range(0, 70).Select(_ => DetailScene.NextLodLight(random, new Vector3(0, -500, 0), type, 0xFFFFFF)).ToArray();
            foreach (var light in lights)
            {
                light.Enabled = true;
            }
            lights[5].Falloff = float.NaN;
            lights[66].Position = new Vector3(0, float.NaN, 0);
            rig.LodLights.Add(DetailScene.Load(test, DetailScene.CreateLodLights(lights)));
        }
        rig.Look(Vector3.Zero);
        rig.Draw(DetailScene.CreateSolids(test, random, Vector3.Zero, 3));
        rig.Draw(DetailScene.CreateSolids(test, random, Vector3.Zero, 3));
        Assert.Empty(rig.Failures);
        Assert.All(ReadSeen(test, rig).Lights, numbers => Assert.Equal([5, 66], numbers));
        Assert.True(new ViewPlanes(rig.Camera.ViewProjMatrix).IsInView(new LightVolume(LightType.Point, new Vector3(0, float.NaN, 0), Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, 1, 0)));
    }

    /// <summary>Where the surface is that a pixel shows, relative to the camera.</summary>
    private static Vector3 GetPlace(WorldRig rig, int pixel, float depth)
    {
        var projection = rig.Camera.ProjMatrix;
        var w = projection.M43 / (depth - projection.M33 / projection.M34);
        var (x, y) = ((pixel % rig.Width + 0.5) / rig.Width * 2 - 1, 1 - (pixel / rig.Width + 0.5) / rig.Height * 2);
        var place = new Vector3((float)(x * w / projection.M11), (float)(y * w / projection.M22), w / projection.M34);
        return Vector3.TransformNormal(place, rig.Camera.ViewInvMatrix);
    }

    /// <summary>Wind, tilt, scale and the camera leave each vertex of the grass in the sphere that is tested.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void GrassStaysInItsSphere(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(21);
        using var rig = new WorldRig(test, true, shadows: false, width: 96, height: 96);
        var other = new Placed(TestModels.Create(test.Device, TestModels.Box(test.Device)), Vector3.Zero) { Entity = null }; // the depth is only written after something solid
        var (most, further, empty) = (0f, 0, 0);
        for (var i = 0; i < 240; i++)
        {
            var origin = i % 4 == 0 ? new Vector3(-3000, 7000, 30) : Vector3.Zero;
            rig.Grass.Clear();
            var grass = DetailScene.CreateGrass(test, random, origin, 1, DetailScene.GrassTypes[i % 6], 1, random.NextFloat(0.1f, 1));
            rig.Grass.Add(grass);
            rig.Wind = new Vector4(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 3)) * (i % 3 == 0 ? 0.2f : i % 3 * 2 - 1);
            var (centre, _) = GetSphere(grass, 0, Vector3.Zero, rig.Wind);
            var yaw = random.NextFloat(-3, 3);
            var distance = i % 2 == 0 ? random.NextFloat(0.5f, 2) : random.NextFloat(2, 8); // the first are pushed aside
            rig.Look(centre, yaw);
            rig.Look(centre - rig.Camera.ViewDirection * distance, yaw);
            other.Position = rig.Camera.Position - rig.Camera.ViewDirection * 50;
            rig.Draw(other);
            Assert.Empty(rig.Failures);
            var depth = rig.ReadDepth().Pixels;
            rig.Present();
            var (seen, reach) = GetSphere(grass, 0, rig.Camera.Position, rig.Wind);
            var (_, still) = GetSphere(grass, 0, rig.Camera.Position, Vector4.Zero);
            var farthest = 0f;
            for (var pixel = 0; pixel < depth.Length; pixel++)
            {
                if (depth[pixel].X != 0)
                {
                    farthest = Math.Max(farthest, (GetPlace(rig, pixel, depth[pixel].X) - seen).Length());
                }
            }
            Assert.True(farthest <= reach, $"Picture {i}: something is {farthest} from the foot, and {reach} is allowed.");
            most = Math.Max(most, farthest / reach);
            further += farthest > still ? 1 : 0;
            empty += farthest == 0 ? 1 : 0;
        }
        output.WriteLine($"At most {most} of the radius, {further} times farther than without wind, {empty} pictures are empty");
        Assert.True(most > 0.6f && further > 5 && empty < 80, $"{most} {further} {empty}");
    }

    /// <summary>Nothing outside of the box that is tested is any brighter because of the light, wherever that is in the view or next to it.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Amd, false)]
    [AdapterData(TestAdapter.Amd, true)]
    public void LightStaysInItsVolume(TestAdapter adapter, bool ofModels)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(22);
        using var rig = new WorldRig(test, true, shadows: false, width: 100, height: 80);
        var solids = DetailScene.CreateSolids(test, random, Vector3.Zero, 60);
        rig.Hour = 1;
        var (lit, dark, most) = (0, 0, new float[3]);
        for (var i = 0; i < 150; i++)
        {
            var type = DetailScene.LightTypes[i % 3];
            rig.LodLights.Clear();
            rig.Lights.Clear();
            rig.Look(DetailScene.NextPlace(random, 5) + Vector3.UnitZ, random.NextFloat(-3, 3), random.NextFloat(-0.8f, 0));
            rig.Draw(solids);
            var before = rig.ReadLit().Pixels;
            var depth = rig.ReadDepth().Pixels;
            rig.Present();

            // at something that can be seen, or else most light nothing
            var target = random.Next(depth.Length);
            var side = Quaternion.RotationAxis(Vector3.UnitZ, random.NextFloat(0, 6)).Multiply(Vector3.UnitX) * (i % 2 * random.NextFloat(0, 12)); // some of these reach into the view from outside
            var place = rig.Camera.Position + (depth[target].X > 0 ? GetPlace(rig, target, depth[target].X) : Vector3.Zero) + side + new Vector3(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(0, 2));
            LightVolume volume;
            if (ofModels)
            {
                var light = DetailScene.NextLight(random, place, type);
                light.Light.OwnerLight!.TimeFlags = 0;
                var known = light.Light;
                if (i % 6 == 5) // a long one, of which only the end is at the target
                {
                    (known.Falloff, known.CapsuleExtent) = (random.NextFloat(1, 4), new Vector3(random.NextFloat(10, 40), 0, 0));
                    var half = light.EntityRotation.Multiply(known.CapsuleExtent).X * 0.5f;
                    place += light.EntityRotation.Multiply(known.Direction) * half * 0.9f - side;
                    light.EntityPosition = place;
                }
                rig.Lights.Add(light);
                volume = new LightVolume(type, place + light.EntityRotation.Multiply(known.Position) - rig.Camera.Position, light.EntityRotation.Multiply(known.Direction), light.EntityRotation.Multiply(known.TangentX),
                    light.EntityRotation.Multiply(known.TangentY), known.Falloff, type == LightType.Capsule ? light.EntityRotation.Multiply(known.CapsuleExtent).X * 0.5f : known.ConeOuterAngle);
            }
            else
            {
                var light = DetailScene.NextLodLight(random, place, type, 0xFFFFFF);
                light.Enabled = true;
                rig.LodLights.Add(DetailScene.Load(test, DetailScene.CreateLodLights(light)));
                volume = GetVolume(type, rig.LodLights[0].Groups[0].Lights[0], rig.Camera.Position);
            }
            DrawHidden(rig, true);
            rig.Draw(solids);
            DrawHidden(rig, false);
            Assert.Empty(rig.Failures);
            var picture = rig.ReadLit();
            var after = picture.Pixels;
            rig.Present();
            rig.Draw(solids);
            rig.ReadLit().AssertSame(picture, $"Picture {i}, {type} light, if it is only drawn when it can be seen.");
            dark += (ofModels ? rig.Shaders.DefScene!.DrawnLights : ReadSeen(test, rig).All) == 0 ? 1 : 0;
            rig.Present();
            for (var pixel = 0; pixel < depth.Length; pixel++)
            {
                if (before[pixel] == after[pixel])
                {
                    continue;
                }
                lit++;
                Assert.True(depth[pixel].X > 0);
                var offset = GetPlace(rig, pixel, depth[pixel].X) - volume.Centre;
                foreach (var axis in new[] { volume.X, volume.Y, volume.Z })
                {
                    var part = Math.Abs(Vector3.Dot(offset, axis)) / axis.LengthSquared();
                    Assert.True(part <= 1, $"Picture {i}: {type} light at {offset}, which is {part} of the way.");
                    most[i % 3] = Math.Max(most[i % 3], part);
                }
            }
        }
        output.WriteLine($"{lit} pixels, at most {string.Join(", ", most)} of the way, {dark} lights not drawn");
        Assert.True(lit > 10000 && dark > 5 && most.All(part => part > 0.9f), $"{lit} {dark} {string.Join(" ", most)}");
    }

    /// <summary>Grass and lights are complete in the frame in which something fails, and in those after it.</summary>
    [Theory]
    [InlineData((int)CullStep.Mark, 1)]
    [InlineData((int)CullStep.Write, 1)]
    [InlineData((int)CullStep.Grass, 1)]
    [InlineData((int)CullStep.Grass, 4)]
    [InlineData((int)CullStep.LodLights, 1)]
    [InlineData((int)CullStep.LodLights, 3)]
    public void AFailureLeavesNoGapInTheFrame(int step, int count)
    {
        using var test = new TestDevice(TestAdapter.Warp);
        var random = new Random(9);
        using var rig = new WorldRig(test, true, shadows: false, width: 64, height: 48);
        var solids = DetailScene.CreateSolids(test, random, Vector3.Zero, 10);
        DetailScene.AddDetails(test, random, rig, Vector3.Zero, 4, 2, 12);
        rig.Look(new Vector3(0, -30, 3));
        rig.Draw(solids);
        var expected = DetailScene.Read(rig);
        rig.Present();
        var left = count;
        Culler(rig).AtStep = current =>
        {
            if ((int)current == step && --left == 0)
            {
                throw new InvalidOperationException("Made to fail.");
            }
        };
        for (var i = 0; i < 3; i++)
        {
            rig.Draw(solids);
            DetailScene.AssertSame(expected, DetailScene.Read(rig), $"Frame {i} from the failure on.");
            rig.Present();
            Assert.Equal(["Made to fail."], rig.Failures);
        }
        Assert.Null(rig.Shaders.GpuScene);
    }
}
