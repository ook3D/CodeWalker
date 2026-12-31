using System.Runtime.CompilerServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What the CPU has to do while the GPU picks, and what happens at the limits and from other threads.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuWorkTests(ITestOutputHelper output)
{
    /// <summary>Counts how often somebody wants to know whether an entity of it is shown.</summary>
    private sealed class CountingArchetype : Archetype
    {
        public int Questions;

        public override MetaName Type => MetaName.CTimeArchetypeDef;

        public override bool IsActive(float hour)
        {
            Questions++;
            return true;
        }
    }

    /// <summary>Entities in view, in rows of 40 that lie behind each other.</summary>
    private static Vector3 GetPlace(int i) => new((i % 40 - 20) * 0.7f, 40 + i / 40 * 0.5f, 0);

    private static void AddMap(Twin side, int count, Func<int, Archetype> getArchetype)
    {
        var first = side.Entities.Count;
        side.AddMap(null, [.. Enumerable.Range(first, count).Select(i => side.Add(RendererRig.Place(getArchetype(i), GetPlace(i), scale: new Vector3(0.1f))))]);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheWorkOfAStillFrameDoesNotGrowWithWhatIsNormal(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var touched = new List<int>();
        foreach (var count in new[] { 200, 4000 })
        {
            using var twins = new WorldTwins(test, false);
            var counting = new List<CountingArchetype>();
            twins.Both(side =>
            {
                var archetype = new CountingArchetype();
                counting.Add(archetype);
                side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)), archetype);
                side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device, shader: TestModels.Cable)));
                for (var i = 0; i < count / 10; i++)
                {
                    side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)));
                }
                AddMap(side, count, i => side.Archetypes[i % 2 == 0 ? 0 : 2 + i % (count / 10)]);
                AddMap(side, 7, _ => side.Archetypes[1]);
            });
            twins.Look(Vector3.Zero);
            twins.FindAll();
            for (var i = 0; i < 12; i++)
            {
                twins.Compare($"Frame {i}.", false);
            }
            counting.ForEach(archetype => archetype.Questions = 0);
            var compared = twins.New.Rig.Shaders.GpuScene!.Compared;
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal(count + 7, twins.Compare($"Still frame {i}.", false).Sum(batch => batch.Meshes.Length));
                Assert.Equal(7, twins.New.Rig.World.Batches.Sum(batch => batch.Geometries.Count));
                touched.Add(twins.New.Rig.Choice!.Touched);
            }
            Assert.Equal(0, counting[0].Questions);
            Assert.Equal(compared, twins.New.Rig.Shaders.GpuScene.Compared); // no model is looked at either
            Assert.True(counting[1].Questions >= 5 * count / 2, $"{counting[1].Questions}"); // the CPU has to ask for each
        }
        output.WriteLine($"Looked at {string.Join(", ", touched)} entities.");
        Assert.All(touched, value => Assert.Equal(touched[0], value));
        Assert.InRange(touched[0], 7, 30);
    }

    /// <summary>All tables are filled to the last row and then grow, while the GPU still draws the frames before.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TheTablesGrowWhileFramesAreDrawn(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var twins = new WorldTwins(test, false);
        void AddModels(int count)
        {
            twins.Both(side =>
            {
                for (var i = 0; i < count; i++)
                {
                    side.AddModel(TestModels.Create(test.Device, [.. Enumerable.Range(0, i % 3 + 1).Select(_ => TestModels.Box(test.Device))]));
                }
            });
            twins.FindAll();
        }
        int[] sizes = [255, 1, 1, 255, 3584, 1, 4095, 5000]; // 256 and 4096 are full tables or pages
        twins.Look(Vector3.Zero);
        AddModels(40);
        var world = 0;
        foreach (var size in sizes)
        {
            AddModels(world == 1 ? 216 : world == 2 ? 1 : 0); // 256 archetypes, and then one more
            twins.Both(side => AddMap(side, size, i => side.Archetypes[i % side.Archetypes.Count]));
            twins.New.Rig.DrawOnly();
            twins.New.Rig.DrawOnly();
            var meshes = twins.Compare($"With {twins.New.Entities.Count} entities.", false).Sum(batch => batch.Meshes.Length);
            Assert.True(meshes >= twins.New.Entities.Count, $"{meshes}");
            world++;
        }
        var choice = twins.New.Rig.Choice!;
        output.WriteLine($"{choice.Nodes.Count} nodes, {choice.Pages.Count} pages, {choice.Archetypes.Count} archetypes, {choice.Parts.Count} parts");
        Assert.True(choice.Nodes.Capacity > 4096 && choice.Pages.Capacity > 16 && choice.Archetypes.Capacity > 256);
        // and they are emptied again
        while (twins.New.Maps.Count(map => twins.New.Rig.Ymaps.ContainsValue(map)) > 1)
        {
            twins.Both(side => side.Rig.Ymaps.Remove(side.Rig.Ymaps.Keys.First()));
            twins.New.Rig.DrawOnly();
            twins.Compare($"Down to {twins.New.Rig.Ymaps.Count} maps.", false);
        }
    }

    /// <summary>A parent is drawn at the place of a child, which can be pages away, and what the CPU draws there cuts the list.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AParentIsCountedWhereItsChildrenAre(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var twins = new WorldTwins(test, false);
        twins.Both(side =>
        {
            for (var i = 0; i < 4; i++)
            {
                side.AddModel(TestModels.Create(test.Device, [.. Enumerable.Range(0, i == 1 ? 5 : 1).Select(_ => TestModels.Box(test.Device))]));
            }
            (side.Models[3].IsLoaded, side.Models[3].LoadQueued) = (false, true);
            side.Renderer.SelectedDrawable = side.Models[2].Key; // the CPU draws it
            var parent = side.Add(RendererRig.Place(side.Archetypes[0], new Vector3(0, 60, 0), 2000, 1000, 600));
            var children = Enumerable.Range(0, 600).Select(i => side.Add(RendererRig.Place(side.Archetypes[i == 590 ? 2 : i == 599 ? 3 : 0],
                new Vector3((i % 30) - 15, i < 580 ? -50 - (i / 30) : 50, 0.01f * i), parent: parent))).ToArray(); // most are behind the camera
            side.AddMap(side.AddMap(null, parent), children);
        });
        twins.Look(Vector3.Zero);
        twins.FindAll();
        int GetMeshes(string what) => twins.Compare(what, false).Sum(batch => batch.Meshes.Count(mesh => mesh.Entity == 0));
        Assert.Equal(1, GetMeshes("A model of one mesh."));
        twins.Both(side => side.Entities[0].SetArchetype(side.Archetypes[1]));
        Assert.Equal(5, GetMeshes("A model of five."));
        Assert.True(twins.New.Rig.Choice!.FramePages.Count >= 3);
    }

    /// <summary>
    /// The CPU knows how much there can be. If it were wrong, the GPU must not write past the end, and the CPU has to notice.
    /// A fault made on purpose, so it stays away from real GPUs.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatHasNoRoomIsNotWritten(bool inList)
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var twins = new WorldTwins(test, false);
        twins.Both(side =>
        {
            side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device)));
            side.AddModel(TestModels.Create(test.Device, TestModels.Box(test.Device, shader: TestModels.Decal, bucket: 2)));
            AddMap(side, 1000, i => side.Archetypes[i % 2]);
        });
        twins.Look(Vector3.Zero);
        twins.FindAll();
        twins.Compare("Before.", false);
        var world = twins.New.Rig.Choice!;
        world.DrawsHidden = true;
        world.HoldsResults = true;
        var words = IndirectCommands.MaterialDrawStride / 4;
        var before = test.Read<uint>(world.Commands!, 1000 * words);
        foreach (var entity in twins.New.Entities) // so that new commands are not like the old ones
        {
            entity._CEntityDef.tintValue = 3;
            entity.NotifyChanged();
        }
        world.AtStep = step =>
        {
            if (step != WorldStep.Choose)
            {
                return;
            }
            if (inList)
            {
                var lists = (List<ListRow>)world.Lists;
                lists[0] = lists[0] with { Capacity = 100 };
            }
            else
            {
                typeof(GpuWorld).GetField("itemCapacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(world, 256);
            }
        };
        twins.New.Rig.Draw();
        var results = test.Read<uint>(world.Results!, 2);
        Assert.Equal(inList ? 400u : 744u, results[0]);
        Assert.Equal(inList ? 600u : 256u, results[1]);
        if (inList)
        {
            var after = test.Read<uint>(world.Commands!, 1000 * words);
            Assert.Equal(100 + 500, Enumerable.Range(0, 1000).Count(i => !before.AsSpan(i * words, words).SequenceEqual(after.AsSpan(i * words, words))));
        }
        world.AtStep = null;
        world.HoldsResults = false;
        for (var i = 0; i < 6 && twins.New.Rig.Choice != null; i++)
        {
            twins.New.Rig.Draw();
        }
        var failure = Assert.Single(twins.New.Rig.World.Failures);
        Assert.Contains("had no room", failure);
        twins.CompareOnCpu("Afterwards.", 1);
    }

    /// <summary>Some displays need the CPU to pick. Nothing may be wrong in the first frame with or without them.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhoPicksCanChangeInEachFrame(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(5);
        using var twins = GpuChoiceTests.CreateWorld(test, random);
        var changes = 0;
        var before = false;
        for (var i = 0; i < 60; i++)
        {
            twins.Look(new Vector3(i * 3 - 90, -100, 5), i * 0.01f);
            for (var j = random.Next(4); j > 0; j--)
            {
                twins.Both(random, GpuChoiceTests.Edit);
            }
            var onCpu = random.Next(2) == 0;
            var changed = onCpu != before;
            changes += changed ? 1 : 0;
            before = onCpu;
            twins.New.Renderer.PicksOnCpu = onCpu && i % 2 == 0;
            twins.Both(side => side.Renderer.SelectionMode = onCpu && i % 2 == 1 ? MapSelectionMode.EntityExtension : MapSelectionMode.None);
            twins.FindAll();
            if (onCpu)
            {
                twins.CompareOnCpu($"Frame {i}.", pictures: changed);
            }
            else
            {
                twins.Compare($"Frame {i}.", changed);
            }
        }
        Assert.True(changes > 20, $"{changes}");
        Assert.NotNull(twins.New.Rig.Choice);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void TwoWindowsPickForThemselves_AndOneCloses(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(21);
        using var first = GpuChoiceTests.CreateWorld(test, random);
        for (var round = 0; round < 2; round++)
        {
            using (var second = GpuChoiceTests.CreateWorld(test, random, shadows: round == 0))
            {
                for (var i = 0; i < 6; i++)
                {
                    foreach (var twins in new[] { first, second })
                    {
                        twins.Look(GpuChoiceTests.NextPosition(random, 200), random.NextFloat(-3, 3));
                        twins.Both(random, GpuChoiceTests.Edit);
                        twins.FindAll();
                        twins.Compare($"Round {round}, frame {i}, {(twins == first ? "first" : "second")} window.", i % 2 == 0);
                    }
                }
                second.New.Rig.DrawOnly(); // closed while that is still drawn
            }
            first.Compare($"Round {round}, alone.");
        }
    }

    /// <summary>
    /// Any thread can report a change: while the frame looks at the reports, after the entity has left, and when the window
    /// is gone.
    /// </summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ChangesAreReportedFromOtherThreads(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(31);
        var twins = GpuChoiceTests.CreateWorld(test, random, shadows: false);
        using var stop = new CancellationTokenSource();
        var reports = 0L;
        var last = new uint[twins.New.Entities.Count];
        var writers = Enumerable.Range(0, 3).Select(part => Task.Run(() =>
        {
            var mine = new Random(part);
            while (!stop.IsCancellationRequested)
            {
                var i = mine.Next(last.Length / 3) * 3 + part;
                if (i < last.Length)
                {
                    last[i] = (uint)mine.Next(4);
                    twins.New.Entities[i]._CEntityDef.tintValue = last[i];
                    twins.New.Entities[i].NotifyChanged();
                    twins.New.Entities[i].Archetype?.NotifyChanged();
                    Interlocked.Increment(ref reports);
                }
                if (mine.Next(50) == 0)
                {
                    Thread.Yield();
                }
            }
        })).ToArray();
        try
        {
            for (var i = 0; i < 60; i++)
            {
                twins.Look(new Vector3(i * 2 - 60, -100, 5));
                if (i % 5 == 4)
                {
                    var name = twins.New.Maps[random.Next(twins.New.Maps.Count)]._CMapData.name;
                    twins.Both(side =>
                    {
                        if (!side.Rig.Ymaps.Remove(name))
                        {
                            side.Rig.Ymaps.Add(name, side.Maps.Single(map => map._CMapData.name == name));
                        }
                    });
                }
                twins.FindAll();
                twins.Compare($"Frame {i}.", false);
            }
            // The last report of each entity counts.
            stop.Cancel();
            Task.WaitAll(writers);
            twins.Both(side =>
            {
                for (var i = 0; i < last.Length; i++)
                {
                    if (last[i] != 0)
                    {
                        side.Entities[i]._CEntityDef.tintValue = last[i]; // was reported already
                    }
                }
            });
            foreach (var entity in twins.Old.Entities)
            {
                entity.NotifyChanged();
            }
            twins.New.Rig.Draw();
            for (var i = 0; i < last.Length; i++)
            {
                var entity = twins.New.Entities[i];
                if (entity.Observer is SceneNode node)
                {
                    Assert.Equal(entity._CEntityDef.tintValue, twins.New.Rig.Shaders.GpuScene!.EntityDraws.Rows[node.Slot].Tint & ~EntityDrawRow.Interior);
                }
            }
        }
        finally
        {
            stop.Cancel();
        }

        // The window closes while others still report.
        using var end = new CancellationTokenSource();
        var late = Task.Run(() =>
        {
            for (var i = 0; !end.IsCancellationRequested; i++)
            {
                twins.New.Entities[i % last.Length].NotifyChanged();
            }
        });
        twins.New.Rig.DrawOnly();
        twins.Dispose();
        Thread.Sleep(20);
        end.Cancel();
        late.Wait();
        Assert.All(twins.New.Entities, entity => Assert.Null(entity.Observer));
        output.WriteLine($"{reports} reports");
        Assert.True(reports > 1000, $"{reports}");
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AMapThatIsGoneIsForgotten(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new RendererRig(test, true, new WorldRig(test, true, shadows: false), false);
        var stays = rig.AddModel(1, TestModels.Create(test.Device, TestModels.Box(test.Device), TestModels.Box(test.Device, shader: TestModels.Cable)));
        rig.AddMap(1, RendererRig.Place(stays, new Vector3(3, 20, 0)));
        var (map, archetype) = Visit(rig, test);
        for (var i = 0; i < 4; i++)
        {
            rig.Draw();
        }
        Assert.True(rig.Renderer.PickedOnGpu);
        for (var i = 0; i < 5 && (map.IsAlive || archetype.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(map.IsAlive);
        Assert.False(archetype.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Map, WeakReference Archetype) Visit(RendererRig rig, TestDevice test)
    {
        var goes = new Archetype { Hash = 2, BSRadius = 2 }; // has no model
        var known = rig.Ymaps[1].AllEntities![0].Archetype;
        var parent = RendererRig.Place(known, new Vector3(0, 20, 0), 100, 60, 2);
        var map = rig.AddMap(2, parent, RendererRig.Place(known, new Vector3(0, 21, 0), parent: parent), RendererRig.Place(goes, new Vector3(1, 21, 0), parent: parent));
        for (var i = 0; i < 4; i++)
        {
            rig.Draw();
        }
        Assert.NotNull(map.AllEntities![2].Observer);
        map.AllEntities[2].NotifyChanged(); // and nobody has looked at that when it leaves
        rig.Ymaps.Remove(2);
        return (new WeakReference(map), new WeakReference(goes));
    }
}
