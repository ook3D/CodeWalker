using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using Xunit;
using Xunit.Abstractions;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What the mouse can hit is what is drawn, also when the CPU has not looked at it.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuPickingTests(ITestOutputHelper output)
{
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void WhatIsDrawnIsFoundInTheSameOrder(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var (drawn, hit, looked, all) = (0, 0, 0, 0);
        for (var seed = 1; seed <= 4; seed++)
        {
            var random = new Random(seed * 7);
            using var twins = GpuChoiceTests.CreateWorld(test, random, shadows: false);
            twins.Both(random, (side, same) =>
            {
                side.Renderer.RenderedDrawablesListEnable = true;
                side.Rig.Thrown.Add(new Entity { EntityDef = side.Add(RendererRig.Place(side.Archetypes[0], new Vector3(3, 90, 2))) }); // in no map
                foreach (var model in side.Models.Where(_ => same.Next(6) == 0))
                {
                    (model.IsLoaded, model.LoadQueued) = (false, true);
                }
            });
            for (var i = 0; i < 40; i++)
            {
                twins.Look(GpuChoiceTests.NextPosition(random, 200), random.NextFloat(-3, 3), random.NextFloat(-0.4f, 0.4f));
                if (i % 4 == 3)
                {
                    twins.Both(random, GpuChoiceTests.ChangeSettings);
                    twins.Both(side => side.Rig.Camera.Update(1 / 60f));
                }
                for (var j = random.Next(6); j > 0; j--)
                {
                    twins.Both(random, GpuChoiceTests.Edit);
                }
                twins.FindAll();
                var what = $"World {seed}, view {i}.";
                twins.Compare(what, false);

                var expected = GetNames(twins.Old, twins.Old.Renderer.RenderedDrawables);
                var found = Find(twins.New);
                Assert.True(expected.SequenceEqual(GetNames(twins.New, found)), $"{what} {found.Count} instead of {expected.Length}.");
                Assert.Equal(expected, GetNames(twins.Old, Find(twins.Old)));
                drawn += expected.Length;

                for (var j = 0; j < 20 && found.Count > 0; j++)
                {
                    var camera = twins.New.Rig.Camera.Position;
                    var target = found[random.Next(found.Count)].Entity!.Position - camera + GpuChoiceTests.NextPosition(random, 2, 2);
                    var ray = new Ray(Vector3.Zero, Vector3.Normalize(j % 4 == 0 ? GpuChoiceTests.NextPosition(random, 1, 1) : target));
                    bool IsHit(RenderedDrawable item) // as in WorldForm.UpdateMouseHits
                    {
                        var sphere = new BoundingSphere(item.Entity!.Position - camera + item.Entity.Orientation.Multiply(item.Archetype!.BSCenter), item.Archetype.BSRadius);
                        return ray.Intersects(ref sphere);
                    }
                    twins.New.Rig.Choice!.Touched = 0;
                    var under = Find(twins.New, ray);
                    looked += twins.New.Rig.Choice.Touched;
                    all += twins.New.Entities.Count;
                    Assert.Equal(GetNames(twins.New, found.Where(IsHit)), GetNames(twins.New, under.Where(IsHit)));
                    Assert.Empty(GetNames(twins.New, under).Except(expected));
                    hit += under.Count(IsHit);
                }
            }
        }
        output.WriteLine($"{drawn} drawn, {hit} hit, looked at {looked} of {all}");
        Assert.True(drawn > 2000 && hit > 1500, $"{drawn}, {hit}");
        Assert.True(looked < all / 20, $"Looked at {looked} of {all}.");
    }

    private static List<RenderedDrawable> Find(Twin side, Ray? ray = null)
    {
        var result = new List<RenderedDrawable>();
        side.Renderer.GetRenderedDrawables(result, ray);
        return result;
    }

    private static (int, int, int)[] GetNames(Twin side, IEnumerable<RenderedDrawable> drawables)
    {
        return [.. drawables.Select(item => (side.Entities.IndexOf(item.Entity!), side.Models.FindIndex(model => model.Key == item.Drawable), side.Archetypes.IndexOf(item.Archetype!)))];
    }

    /// <summary>Nothing is listed for the mouse as long as nobody wants to select something.</summary>
    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void NothingIsFoundUnlessItIsAskedFor(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var twins = GpuChoiceTests.CreateWorld(test, new Random(3), shadows: false);
        twins.Look(new Vector3(0, -150, 5));
        twins.FindAll();
        Assert.NotEmpty(twins.Compare("A frame.", false));
        Assert.Empty(Find(twins.New));
        twins.New.Renderer.RenderedDrawablesListEnable = true;
        twins.New.Rig.Draw();
        Assert.True(twins.New.Renderer.PickedOnGpu);
        Assert.NotEmpty(Find(twins.New));
    }
}
