using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using Xunit;
using Xunit.Abstractions;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>A LOD light is off exactly as long as the light of the model that it stands for is there.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class LightSwapTests(ITestOutputHelper output)
{
    /// <summary>The lights of the graphics card are what they would be if the buffer was made again, as it was before.</summary>
    private static void AssertSame(TestDevice test, RenderableLODLights expected, RenderableLODLights actual, string what)
    {
        Assert.Equal(expected.IsLoaded, actual.IsLoaded);
        Assert.Equal(expected.Groups.Select(group => (group.Type, group.Lights.Length)), actual.Groups.Select(group => (group.Type, group.Lights.Length)));
        foreach (var (a, b) in expected.Groups.Zip(actual.Groups))
        {
            if (!expected.IsLoaded)
            {
                Assert.Null(b.Buffer);
                continue;
            }
            var bytes = MemoryMarshal.AsBytes(a.Lights.AsSpan()).ToArray();
            Assert.True(bytes.AsSpan().SequenceEqual(MemoryMarshal.AsBytes(b.Lights.AsSpan())), $"{what} The {a.Type} lights are different.");
            Assert.True(bytes.AsSpan().SequenceEqual(test.Read(b.Buffer!.Buffer!, bytes.Length)), $"{what} The {a.Type} lights are different on the GPU.");
        }
    }

    /// <summary>Two windows show the same map, and each finds out for itself what goes on and off.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheLightsAreThoseOfANewBuffer(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(31);
        var ymap = DetailScene.CreateLodLights([.. Enumerable.Range(0, 300).Select(i => DetailScene.NextLodLight(random, DetailScene.NextPlace(random), DetailScene.LightTypes[i % 3]))]);
        RenderableCache Open()
        {
            var cache = new RenderableCache { UnloadTime = double.MaxValue };
            cache.OnDeviceCreated(test.Device);
            return cache;
        }
        var windows = Enumerable.Range(0, 2).Select(_ => (New: Open(), Old: Open())).ToArray();
        void Both(Action<RenderableCache> action)
        {
            foreach (var (first, second) in windows)
            {
                action(first);
                action(second);
            }
        }
        var (toggled, stale) = (0, 0);
        for (var i = 0; i < 160; i++)
        {
            var lights = ymap.LODLights!.LodLights;
            var kind = i < 3 ? 3 : random.Next(12); // at first nobody has loaded anything yet
            switch (kind)
            {
                case 0: // changed in the project window
                    var light = lights[random.Next(lights.Length)];
                    light.Type = DetailScene.LightTypes[random.Next(3)];
                    light.TimeFlags = (uint)random.Next(1 << 24);
                    light.Position += Vector3.UnitX;
                    Both(cache => cache.Invalidate(light));
                    break;
                case 1:
                    var added = DetailScene.NextLodLight(random, Vector3.Zero, DetailScene.LightTypes[random.Next(3)]);
                    ymap.AddLodLight(added);
                    if (random.Next(2) == 0) // or it is only found out with the next light that goes on or off
                    {
                        Both(cache => cache.Invalidate(added));
                    }
                    break;
                case 2:
                    Assert.True(ymap.RemoveLodLight(lights[random.Next(lights.Length)]));
                    if (random.Next(2) == 0)
                    {
                        Both(cache => cache.Invalidate(ymap.LODLights.LodLights[0]));
                    }
                    break;
                default:
                    var share = random.Next(4) == 0 ? 0.9 : 0.01; // more than are written one by one, or a few
                    foreach (var other in lights.Where(_ => random.NextDouble() < share))
                    {
                        other.Enabled = !other.Enabled;
                        toggled++;
                    }
                    var (window, old) = windows[random.Next(2)];
                    window.UpdateEnabled(ymap.LODLights, test.Device);
                    old.InvalidateImmediate(ymap.LODLights);
                    break;
            }
            Both(cache =>
            {
                cache.RenderThreadSync();
                cache.GetRenderableLODLights(ymap);
                if (i > 1)
                {
                    cache.ContentThreadProc();
                }
            });
            foreach (var (window, old) in windows)
            {
                AssertSame(test, old.GetRenderableLODLights(ymap), window.GetRenderableLODLights(ymap), $"Step {i}, kind {kind}.");
            }
            var flags = windows.Select(window => window.New.GetRenderableLODLights(ymap).Groups.SelectMany(group => group.Lights).Select(item => item.TimeAndStateFlags).ToArray()).ToArray();
            stale += flags[0].SequenceEqual(flags[1]) ? 0 : 1;
            test.Context.Submit();
            test.Device.EndFrame();
        }
        Both(cache => cache.OnDeviceDestroyed());
        output.WriteLine($"{toggled} switched, and the windows were different {stale} times");
        Assert.True(stale > 20, $"{stale}");
    }

    /// <summary>Parts are replaced where they are, while the GPU may still read what was there in the frames before.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void PartsAreReplacedForTheNextFrameOnly(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(8);
        var data = Enumerable.Range(0, 12).Select(i => Enumerable.Range(0, i % 3 == 0 ? 60000 : random.Next(1, 300)).Select(_ => random.Next()).ToArray()).ToArray();
        Buffer Create(int[] numbers) => Buffer.Create<int>(test.Device, BindFlags.ShaderResource, numbers, numbers.Length * 4, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4);
        var buffers = data.Select(Create).ToArray(); // the first parts are replaced before anything of these has arrived
        var copies = new List<(int[] Expected, Buffer Copy)>();
        for (var frame = 0; frame < 40; frame++)
        {
            for (var i = 0; i < buffers.Length; i++)
            {
                var numbers = data[i];
                if (random.Next(20) == 0)
                {
                    buffers[i].Dispose();
                    buffers[i] = Create(numbers);
                }
                for (var update = random.Next(4); update > 0; update--) // some of them overlap
                {
                    var parts = new (int Offset, int Size)[random.Next(1, 5)];
                    for (var j = 0; j < parts.Length; j++)
                    {
                        var start = random.Next(numbers.Length);
                        var count = random.Next(2) == 0 ? 1 : random.Next(1, numbers.Length - start + 1);
                        for (var k = start; k < start + count; k++)
                        {
                            numbers[k] = random.Next();
                        }
                        parts[j] = (start * 4, count * 4);
                    }
                    test.Device.QueueUpdate(buffers[i].BufferCore, MemoryMarshal.AsBytes(numbers.AsSpan()), parts);
                }
                var copy = GpuScene.CreateTable(test.Device, numbers.Length, 4);
                test.Context.CopyResource(buffers[i], copy);
                copies.Add((numbers.ToArray(), copy));
            }
            test.Context.Submit(); // without waiting for it
            test.Device.EndFrame();
        }
        for (var i = 0; i < copies.Count; i++)
        {
            Assert.True(copies[i].Expected.AsSpan().SequenceEqual(test.Read<int>(copies[i].Copy, copies[i].Expected.Length)), $"Frame {i / 12}, buffer {i % 12}.");
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => test.Device.QueueUpdate(buffers[1].BufferCore, MemoryMarshal.AsBytes(data[1].AsSpan()), [(data[1].Length * 4, 4)]));
        Assert.Throws<ArgumentException>(() => test.Device.QueueUpdate(copies[1].Copy.BufferCore, MemoryMarshal.AsBytes(copies[1].Expected.AsSpan()), [(0, 4)]));
    }

    /// <summary>The lights of a map take the memory that they need, and not 64 KB for a few of them.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ManyMapsWithFewLightsShareTheirMemory(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(12);
        var solids = DetailScene.CreateSolids(test, random, Vector3.Zero);
        var maps = Enumerable.Range(0, 200).Select(i => DetailScene.CreateLodLights([.. Enumerable.Range(0, i % 5 + 1)
            .Select(_ => DetailScene.NextLodLight(random, DetailScene.NextPlace(random, 6), DetailScene.LightTypes[random.Next(3)], Hours))])).ToArray();
        var count = maps.Sum(map => map.LODLights!.LodLights.Length);
        var rigs = Enumerable.Range(0, 2).Select(i => new WorldRig(test, i == 0, shadows: false, width: 120, height: 72)).ToArray();
        var caches = rigs.Select(_ => new RenderableCache { UnloadTime = double.MaxValue }).ToArray();
        foreach (var cache in caches)
        {
            cache.OnDeviceCreated(test.Device);
        }
        var blocks = test.Device.StaticBuffers.BlockCount;
        var swapped = 0;
        for (var i = 0; i < 24; i++)
        {
            foreach (var map in maps.Where(_ => i > 0 && random.Next(4) == 0))
            {
                var light = map.LODLights!.LodLights[random.Next(map.LODLights.LodLights.Length)];
                light.Enabled = !light.Enabled;
                caches[0].UpdateEnabled(map.LODLights, test.Device);
                caches[1].InvalidateImmediate(map.LODLights);
                swapped++;
            }
            for (var j = 0; j < 2; j++)
            {
                rigs[j].LodLights.Clear();
                rigs[j].LodLights.AddRange(maps.Take(10 * (i + 1)).Select(map => caches[j].GetRenderableLODLights(map))); // so that the buffer for all of them has to grow
                while (rigs[j].LodLights.Any(lights => !lights.IsLoaded))
                {
                    caches[j].ContentThreadProc();
                }
                rigs[j].Look(DetailScene.NextPlace(new Random(i), 5) + Vector3.UnitZ, i * 0.7f);
                rigs[j].Draw(solids);
                Assert.Empty(rigs[j].Failures);
            }
            DetailScene.AssertSame(DetailScene.Read(rigs[1]), DetailScene.Read(rigs[0]), $"Frame {i}.");
            foreach (var rig in rigs)
            {
                rig.Present();
            }
        }
        var buffers = rigs[0].LodLights.SelectMany(lights => lights.Groups).Select(group => group.Buffer!.Buffer!.BufferCore).ToArray();
        Assert.All(buffers, buffer => Assert.Null(buffer.Native)); // none has a resource of its own
        Assert.Equal(count * 80, buffers.Sum(buffer => buffer.Range.Size));
        Assert.Equal(count * 80, caches[0].TotalGraphicsMemoryUse);
        Assert.InRange(test.Device.StaticBuffers.BlockCount, 1, blocks + 1);
        var seen = rigs[0].Shaders.GpuScene!.Culler.SeenLights!.Description.SizeInBytes;
        output.WriteLine($"{count} lights in {buffers.Length} buffers of {maps.Length} maps take {count * 80} bytes, and {seen} for those that are drawn; {swapped} went on or off");
        Assert.InRange(seen, 1, buffers.Length * 2 * GpuCuller.GroupSize * 80);
        foreach (var cache in caches)
        {
            cache.OnDeviceDestroyed();
        }
        foreach (var rig in rigs)
        {
            rig.Dispose();
        }
    }

    private const uint Hours = 0xFFFFFF;

    /// <summary>Lamps on a road with LOD lights, some of which are in two maps.</summary>
    private sealed class Road(TestDevice test, Twin side)
    {
        public readonly List<YmapEntityDef> Lamps = [];
        public YmapFile Parent = null!;
        public YmapFile[] Lights = [];

        public void Build(Random random)
        {
            var box = side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 1, false, solid: true), solid: true)));
            var lamps = Enumerable.Range(0, 3).Select(i =>
            {
                var model = TestModels.Create(test.Device, TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 2, false, solid: true), solid: true));
                var lights = Enumerable.Range(0, i + 1).Select(_ => new CLightAttr
                {
                    Type = LightType.Point,
                    Position = new Vector3(random.NextFloat(-1, 1), random.NextFloat(-1, 1), 2),
                    Falloff = 12,
                    FalloffExponent = 8,
                    Intensity = 5,
                    ColorR = 250,
                    ColorG = (byte)random.Next(256),
                    Direction = -Vector3.UnitZ,
                    Tangent = Vector3.UnitX,
                }).ToArray();
                ((gtaDrawable)model.Key).Lights = new atArray<CLightAttr> { data_items = lights };
                model.InitLights(lights);
                return (Archetype: side.AddModel(model), model.Key);
            }).ToArray();
            var ground = side.Add(RendererRig.Place(box, new Vector3(0, 100, -3), 5000, scale: new Vector3(30, 150, 1)));
            for (var i = 0; i < 24; i++)
            {
                var (archetype, key) = lamps[i % 3];
                var lamp = side.Add(RendererRig.Place(archetype, new Vector3(i % 2 * 12 - 6, i * 8, 0), 25 + i % 5 * 4));
                lamp.EnsureLights(key);
                Lamps.Add(lamp);
            }
            side.AddMap(null, ground);
            side.AddMap(null, [.. Lamps]);
            Parent = side.AddMap(null);
            Parent.DistantLODLights = new YmapDistantLODLights { Ymap = Parent };
            var all = Lamps.SelectMany(lamp => lamp.Lights!).ToArray();
            YmapLODLight Create(YmapEntityDef.LightInstance light)
            {
                var result = DetailScene.NextLodLight(random, light.Position, LightType.Point, Hours);
                (result.Hash, result.Falloff, result.Enabled) = (light.Hash, 12, true);
                return result;
            }
            var others = Enumerable.Range(0, 60).Select(i => DetailScene.NextLodLight(random, new Vector3(random.NextFloat(-9, 9), random.NextFloat(0, 200), 1), DetailScene.LightTypes[i % 3], Hours)).ToArray();
            foreach (var other in others)
            {
                other.Enabled = true;
            }
            Lights = [AddLights([.. all.Select(Create), .. others]), AddLights([.. all.Where((_, i) => i % 4 == 0).Select(Create)])];
        }

        private YmapFile AddLights(YmapLODLight[] lights)
        {
            var map = side.AddMap(Parent);
            map.LODLights = new YmapLODLights { Ymap = map };
            DetailScene.SetLights(map, lights);
            return map;
        }
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Amd, false)]
    [AdapterData(TestAdapter.Amd, true)]
    public void LightsSwapInTheSameFrame(TestAdapter adapter, bool picksOnCpu)
    {
        using var test = new TestDevice(adapter);
        // in the second one the buffers are made again whenever a light goes on or off
        var sides = Enumerable.Range(0, 2).Select(_ => new Twin(new RendererRig(test, true, new WorldRig(test, true, shadows: false, width: 96, height: 64), picksOnCpu))).ToArray();
        var roads = sides.Select(side => new Road(test, side)).ToArray();
        foreach (var road in roads)
        {
            road.Build(new Random(5));
        }
        var old = sides[1].Rig;
        old.World.Enqueued = () =>
        {
            foreach (var lights in old.Lods.UpdateLodLights)
            {
                old.Cache.InvalidateImmediate(lights);
            }
        };
        void Both(Action<Twin, Road> action)
        {
            for (var i = 0; i < 2; i++)
            {
                action(sides[i], roads[i]);
            }
        }
        Both((side, _) =>
        {
            side.Rig.Cache.UnloadTime = double.MaxValue;
            side.Rig.World.Look(Vector3.Zero);
            WorldTwins.FindAll(side);
        });
        var (swaps, lit, off) = (0, 0, 0);
        var shown = new HashSet<uint>();
        for (var i = 0; i < 130; i++)
        {
            Both((side, road) =>
            {
                var rig = side.Rig;
                var map = road.Lights[i / 20 % 2];
                switch (i)
                {
                    case 20 or 60: // the map is gone, and comes back
                        rig.Ymaps.Remove(map._CMapData.name);
                        break;
                    case 23 or 66:
                        rig.Ymaps[map._CMapData.name] = map;
                        break;
                    case 30: // the light that a lamp nearby stands for moves away from it
                        var moved = road.Lights[0].LODLights!.LodLights[9];
                        moved.Position += new Vector3(0, 0, 1);
                        rig.Cache.Invalidate(moved);
                        break;
                    case 36:
                        var added = DetailScene.NextLodLight(new Random(1), new Vector3(0, 60, 1), LightType.Spot, Hours);
                        added.Enabled = true;
                        road.Lights[1].AddLodLight(added);
                        rig.Cache.Invalidate(added);
                        break;
                    case 41 or 42: // what is on right now, and what is off
                        var removed = road.Lights[0].LODLights!.LodLights.First(light => light.Enabled == (i == 41));
                        Assert.True(road.Lights[0].RemoveLodLight(removed));
                        rig.Cache.Invalidate(road.Lights[0].LODLights!.LodLights[0]);
                        break;
                    case 50: // both at once, with the edit and the switch in the same frame
                        var edited = road.Lights[0].LODLights!.LodLights[20];
                        edited.Colour = SharpDX.Color.Red;
                        rig.Cache.Invalidate(edited);
                        road.Lamps[7].SetPosition(road.Lamps[7].Position + new Vector3(0, 500, 0));
                        break;
                    case 55:
                        road.Lamps[7].SetPosition(road.Lamps[7].Position - new Vector3(0, 500, 0));
                        break;
                    case 72 or 78: // all of them, by a setting
                        rig.Renderer.renderlights = i == 78;
                        break;
                }
                // along the road, then elsewhere and back
                rig.World.Look(i is > 85 and < 90 ? new Vector3(900, 0, 0) : new Vector3(0, (i < 90 ? i : 180 - i) * 1.7f - 20, 1), i % 7 * 0.05f, -0.1f);
                rig.Cache.RenderThreadSync();
                rig.World.Draw(rig.RenderWorld);
                Assert.Empty(rig.World.Failures);
                Assert.Equal(!picksOnCpu, rig.Renderer.PickedOnGpu);
            });
            var pictures = sides.Select(side => DetailScene.Read(side.Rig.World)).ToArray();
            DetailScene.AssertSame(pictures[1], pictures[0], $"Frame {i}.");
            Both((side, road) =>
            {
                side.Rig.World.Present();
                foreach (var _ in road.Lights) // one of them at a time
                {
                    side.Rig.Cache.ContentThreadProc();
                }
            });

            var lods = sides[0].Rig.Lods;
            var visible = lods.VisibleLightsPrev.Select(light => light.Hash).ToHashSet();
            swaps += visible.Count(hash => !shown.Contains(hash)) + shown.Count(hash => !visible.Contains(hash));
            shown = visible;
            foreach (var map in roads[0].Lights.Where(map => sides[0].Rig.Ymaps.ContainsValue(map)))
            {
                var item = sides[0].Rig.Cache.GetRenderableLODLights(map);
                if (!item.IsLoaded)
                {
                    continue;
                }
                foreach (var group in item.Groups)
                {
                    var known = map.LODLights!.LodLights.Where(light => light.Type == group.Type).ToArray();
                    var flags = test.Read<RenderableLODLights.LODLight>(group.Buffer!.Buffer!, group.Lights.Length).Select(light => light.TimeAndStateFlags & Hours).ToArray();
                    Assert.Equal(known.Length, flags.Length);
                    for (var j = 0; j < flags.Length; j++)
                    {
                        Assert.Equal(known[j].Enabled ? Hours : 0, flags[j]);
                        lit += flags[j] != 0 ? 1 : 0;
                        // the last of those with the same hash is the one that is switched. One whose map was gone in between can be left
                        // on or off, as nobody finds it then
                        if (i < 20 && lods.LodLightsDict.GetValueOrDefault(known[j].Hash) == known[j])
                        {
                            Assert.True(known[j].Enabled != visible.Contains(known[j].Hash), $"Frame {i}: light {j} is on {known[j].Enabled}.");
                            off += known[j].Enabled ? 0 : 1;
                        }
                    }
                }
            }
        }
        output.WriteLine($"{swaps} lights went on or off, {lit} LOD lights were on, {off} off at first");
        Assert.True(swaps > 100 && lit > 1000 && off > 100, $"{swaps} {lit} {off}");
        foreach (var side in sides)
        {
            side.Rig.Dispose();
        }
    }
}
