using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// A model without lights leaves an entity with an empty list of them. That must not count as lights at the origin of the
/// world, or all that was drawn once is in view whenever that place is.
/// </summary>
[Collection(Direct3D12Collection.Name)]
public sealed class LightBoxTests
{
    private const uint Crate = 0x4321;
    private const uint Lamp = 0x4322;

    [Theory]
    [AdapterData(TestAdapter.Nvidia, false, 0)]
    [AdapterData(TestAdapter.Nvidia, true, 0)]
    [AdapterData(TestAdapter.Nvidia, false, 600)]
    [AdapterData(TestAdapter.Nvidia, true, 600)]
    [AdapterData(TestAdapter.Amd, false, 0)]
    [AdapterData(TestAdapter.Amd, true, 0)]
    [AdapterData(TestAdapter.Amd, false, 600)]
    [AdapterData(TestAdapter.Amd, true, 600)]
    public void WithTheOriginInView_OnlyRealLightsKeepAnEntity(TestAdapter adapter, bool gpuDriven, float originAt)
    {
        using var test = new TestDevice(adapter);
        var (all, allShadows, count) = Draw(test, gpuDriven, originAt, true);
        var (expected, expectedShadows, expectedCount) = Draw(test, gpuDriven, originAt, false);
        Assert.Equal(4, expectedCount);
        Assert.Equal(expectedCount, count);
        Assert.True(expected.Covered > 0);
        all.AssertSame(expected);
        Assert.Equal(expectedShadows, allShadows);
        Assert.Contains(expectedShadows, depth => depth != expectedShadows[0]);
    }

    /// <summary>The same place with all objects, or only with those that belong into the frame.</summary>
    private static (Picture, float[], int) Draw(TestDevice test, bool gpuDriven, float originAt, bool all)
    {
        using var rig = new RendererRig(test, gpuDriven);
        var box = TestModels.Create(test.Device, TestModels.Box(test.Device));
        ((gtaDrawable)box.Key).Lights = new atArray<CLightAttr> { data_items = [] };
        var crate = rig.AddModel(Crate, box);
        var shining = TestModels.Create(test.Device, TestModels.Box(test.Device));
        var light = new CLightAttr { Falloff = 30, Direction = -Vector3.UnitZ, Tangent = Vector3.UnitX };
        ((gtaDrawable)shining.Key).Lights = new atArray<CLightAttr> { data_items = [light] };
        shining.InitLights([light]);
        var lamp = rig.AddModel(Lamp, shining);

        // the view is along +Y, with the origin of the world in front of it or behind it
        var camera = new Vector3(0, -100 + originAt, 0);
        YmapEntityDef At(Archetype archetype, float x, float y, Renderable? searched = null)
        {
            var result = RendererRig.Place(archetype, camera + new Vector3(x, y, 0));
            result.EnsureLights(searched?.Key!);
            Assert.Equal(searched == null, result.Lights == null);
            return result;
        }
        List<YmapEntityDef> entities = [At(crate, 0, 20), At(lamp, 20, 0, shining), At(lamp, -20, 0, shining), At(lamp, 0, -20, shining)]; // their light reaches into the view
        if (all)
        {
            entities.AddRange([At(crate, 60, 0), At(crate, -60, 0), At(crate, 0, -60)]);
            entities.AddRange([At(crate, 61, 0, box), At(crate, -61, 0, box), At(crate, 0, -61, box)]);
            entities.Add(At(lamp, 0, -80, shining));
        }
        rig.AddMap(1, [.. entities]);
        rig.World.Look(camera);
        rig.Draw();
        rig.Draw();
        var picture = rig.Draw();
        Assert.Empty(rig.World.Failures);
        return (picture, rig.World.ReadShadows(), rig.Lods.VisibleLeaves.Count);
    }

    [Fact]
    public void AModelWithoutLightsIsSearchedOnlyOnce()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var rig = new RendererRig(test, false);
        var box = TestModels.Create(test.Device, TestModels.Box(test.Device));
        ((gtaDrawable)box.Key).Lights = new atArray<CLightAttr> { data_items = [] };
        var crate = rig.AddModel(Crate, box);
        var entity = RendererRig.Place(crate, new Vector3(0, 10, 0));
        rig.AddMap(1, entity);
        rig.Draw();
        var found = entity.Lights;
        Assert.NotNull(found);
        Assert.False(entity.HasLights);
        rig.Draw();
        Assert.Same(found, entity.Lights);
    }
}
