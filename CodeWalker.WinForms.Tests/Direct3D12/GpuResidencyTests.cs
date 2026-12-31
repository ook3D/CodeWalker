using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Models and textures are asked for and kept although nobody walks over the entities that show them.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuResidencyTests(ITestOutputHelper output)
{
    private static void Forget(Twin side)
    {
        foreach (var model in side.Models)
        {
            model.LastUseTime = 0;
        }
    }

    private static bool[] GetUsed(Twin side) => [.. side.Models.Select(model => model.LastUseTime != 0)];

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AsksForTheSameModelsAsTheCpu(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var asked = 0;
        for (var seed = 1; seed <= 4; seed++)
        {
            var random = new Random(seed);
            using var twins = GpuChoiceTests.CreateWorld(test, random, shadows: false, models: 200);
            for (var i = 0; i < 6; i++)
            {
                twins.Look(GpuChoiceTests.NextPosition(random, 250), random.NextFloat(-3, 3));
                for (var j = 0; j < 14; j++)
                {
                    twins.Both(side => side.Rig.Draw()); // what was asked for before the jump, and may be for some frames after it
                }
                twins.Both(Forget);
                for (var j = 0; j < 8; j++)
                {
                    twins.Both(side => side.Rig.Draw());
                }
                Assert.True(twins.New.Renderer.PickedOnGpu);
                var (actual, expected) = (GetUsed(twins.New), GetUsed(twins.Old));
                asked += expected.Count(used => used);
                Assert.True(actual.SequenceEqual(expected), $"World {seed}, view {i}. Only on the CPU: {Find(expected, actual)}. Only on the GPU: {Find(actual, expected)}. Both: {expected.Count(used => used)}.");
            }
        }
        output.WriteLine($"{asked} models");
        Assert.True(asked > 500, $"{asked}");

        static string Find(bool[] first, bool[] second) => string.Join(" ", Enumerable.Range(0, first.Length).Where(i => first[i] && !second[i]));
    }

    /// <summary>What is loaded is touched in turn, and never all in one frame.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void OnlySomeAreAskedForInEachFrame(TestAdapter adapter)
    {
        const int count = 300;
        using var test = new TestDevice(adapter);
        using var twins = new WorldTwins(test, false);
        twins.Both(side =>
        {
            var entities = new List<YmapEntityDef>();
            for (var i = 0; i < count; i++)
            {
                var archetype = side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)));
                entities.Add(side.Add(RendererRig.Place(archetype, new Vector3(i % 20 - 10, 30 + i / 20, 0))));
            }
            side.AddMap(null, [.. entities]);
        });
        twins.Look(Vector3.Zero);
        twins.FindAll();
        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(count, twins.Compare($"Frame {i}.", false).Sum(batch => batch.Meshes.Length));
        }
        var asked = new HashSet<int>();
        for (var i = 0; i < 10; i++)
        {
            Forget(twins.New);
            twins.New.Rig.Draw();
            var now = GetUsed(twins.New);
            Assert.InRange(now.Count(used => used), 1, Renderer.PrefetchRequestCount(count, 0, 10));
            asked.UnionWith(Enumerable.Range(0, count).Where(j => now[j]));
        }
        Assert.Equal(count, asked.Count);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatIsShownIsNeverUnloaded(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var (kept, unloaded) = (0, 0);
        for (var seed = 1; seed <= 12; seed++)
        {
            var random = new Random(seed);
            using var twins = GpuChoiceTests.CreateWorld(test, random, shadows: false, models: 120);
            twins.Both(random, (side, same) =>
            {
                foreach (var model in side.Models.Where(_ => same.Next(10) == 0)) // so that parents stand in for their children
                {
                    (model.IsLoaded, model.LoadQueued) = (false, true);
                }
            });
            var textures = twins.New.Models.SelectMany(model => model.AllModels).SelectMany(model => model.Geometries).SelectMany(geometry => geometry.RenderableTextures).OfType<RenderableTexture>().Where(texture => texture.IsLoaded).Distinct().ToArray();
            foreach (var texture in textures)
            {
                texture.Key = new Texture();
                twins.New.Rig.Remember(texture);
            }
            twins.Look(GpuChoiceTests.NextPosition(random, 200), random.NextFloat(-3, 3));
            for (var i = 0; i < 4; i++)
            {
                twins.Both(side => side.Rig.Draw());
            }
            // The camera jumps, and what the GPU has said is about where it was before.
            twins.New.Rig.Choice!.HoldsResults = true;
            twins.Look(GpuChoiceTests.NextPosition(random, 200), random.NextFloat(-3, 3));
            twins.FindAll();
            var drawn = twins.Compare($"World {seed}.", false, false).SelectMany(batch => batch.Meshes).Select(mesh => mesh.Model).ToHashSet();
            var before = GetLoaded(twins.New);
            Forget(twins.New);
            foreach (var texture in textures)
            {
                texture.LastUseTime = 0;
            }
            twins.New.Rig.EndFrame();
            var after = GetLoaded(twins.New);
            Assert.All(drawn, model => Assert.True(after[model], $"World {seed}. Model {model} was unloaded."));
            foreach (var texture in drawn.Select(model => twins.New.Models[model]).SelectMany(model => model.AllModels).SelectMany(model => model.Geometries).SelectMany(geometry => geometry.RenderableTextures))
            {
                Assert.True(texture is not { IsLoaded: false } || !textures.Contains(texture), $"World {seed}. A texture was unloaded.");
            }
            kept += after.Count(loaded => loaded);
            unloaded += before.Zip(after).Count(pair => pair.First && !pair.Second);
            twins.Compare($"World {seed}, the frame after it.", false, false);
        }
        output.WriteLine($"{kept} models kept, {unloaded} unloaded");
        Assert.True(kept > 100 && unloaded > 300, $"{kept} models kept, {unloaded} unloaded");

        static bool[] GetLoaded(Twin side) => [.. side.Models.Select(model => model.IsLoaded)];
    }
}
