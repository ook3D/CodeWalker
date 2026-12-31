using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// The distance that an entity is drawn with decides in which order fences and glass are blended, and whether it casts a
/// shadow. It must not depend on how the camera got to where it is.
/// </summary>
[Collection(Direct3D12Collection.Name)]
public sealed class DrawDistanceTests
{
    private const uint Fence = 0x1234;

    private static Renderable CreateFence(TestDevice test) => TestModels.Create(test.Device, TestModels.Box(test.Device));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChildrenHaveTheDistanceOfThisFrameHoweverTheCameraCame(bool gpuDriven)
    {
        using var test = new TestDevice(TestAdapter.Warp);
        foreach (var start in new[] { 10, 100, 260 })
        {
            using var rig = new RendererRig(test, gpuDriven);
            var fence = rig.AddModel(Fence, CreateFence(test));
            var parent = RendererRig.Place(fence, Vector3.Zero, 1000, 50, 3);
            var children = new[] { 5, 20, 40 }.Select(y => RendererRig.Place(fence, new Vector3(0, y, 0), 250, parent: parent)).ToArray();
            rig.AddMap(1, [parent, .. children]);
            for (var y = start; y >= 0; y -= 10)
            {
                rig.World.Look(new Vector3(0, -y, 0));
                rig.Pick();
            }
            Assert.Equal([5f, 20f, 40f], rig.Enqueued.Select(geometry => geometry.Inst.Distance));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EntitiesInsideAnInteriorHaveADistance(bool gpuDriven)
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var rig = new RendererRig(test, gpuDriven);
        var fence = rig.AddModel(Fence, CreateFence(test));
        var interior = RendererRig.Place(null, new Vector3(0, 10, 0));
        (interior.BBCenter, interior.BBExtent) = (interior.Position, new Vector3(50));
        interior.Archetype = new MloArchetype();
        interior.IsMlo = true;
        interior.MloInstance = new MloInstanceData(interior, null);
        var chairs = new[] { 12, 7, 30 }.Select(y => RendererRig.Place(fence, new Vector3(0, y, 0))).ToArray();
        foreach (var chair in chairs)
        {
            chair.MloParent = interior;
        }
        interior.MloInstance.Entities = chairs[..2];
        var set = new MloInstanceEntitySet(new MCMloEntitySet(), interior.MloInstance) { Visible = true };
        set.Entities.Add(chairs[2]);
        interior.MloInstance.EntitySets = [set];
        rig.AddMap(1, interior);
        rig.Pick();
        Assert.Equal([12f, 7f, 30f], rig.Enqueued.Select(geometry => geometry.Inst.Distance));
        rig.World.Look(new Vector3(0, 5, 0));
        rig.Pick();
        Assert.Equal([7f, 2f, 25f], rig.Enqueued.Select(geometry => geometry.Inst.Distance));
    }

    [Fact]
    public void TheMapHasOneDistanceForAll()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var rig = new RendererRig(test, false);
        var fence = rig.AddModel(Fence, CreateFence(test));
        rig.AddMap(1, RendererRig.Place(fence, new Vector3(0, 5, 0)), RendererRig.Place(fence, new Vector3(0, 20, 0)));
        rig.Renderer.MapViewEnabled = rig.Camera.IsMapView = rig.Camera.IsOrthographic = true;
        rig.Camera.OrthographicSize = 120;
        rig.Camera.Update(1 / 60f);
        rig.Pick();
        Assert.True(rig.Camera.OrthographicSize > 50);
        Assert.Equal([rig.Camera.OrthographicSize, rig.Camera.OrthographicSize], rig.Enqueued.Select(geometry => geometry.Inst.Distance));
    }

    [Fact]
    public void WhatIsLoadedAheadDependsOnTheDistanceOfThisFrame()
    {
        var parent = new YmapEntityDef { LodDist = 1000, ChildLodDist = 50, Position = Vector3.Zero, _CEntityDef = new CEntityDef { numChildren = 2 } };
        var child = new YmapEntityDef { LodDist = 1, Position = new Vector3(0, 500, 0) };
        parent.AddChildDirect(child); // the other one is missing, so the parent is shown and its distance not needed for more
        var grandparent = new YmapEntityDef { LodDist = 5000, ChildLodDist = 2000, Position = Vector3.Zero, _CEntityDef = new CEntityDef { numChildren = 1 } };
        grandparent.AddChildDirect(parent);
        foreach (var entity in new[] { parent, child, grandparent })
        {
            entity.BBExtent = new Vector3(1e6f);
        }
        var ymap = new YmapFile { AllEntities = [grandparent, parent, child], _CMapData = new CMapData { name = 1 } };
        var manager = new RenderLodManager();
        var camera = new Camera(0, 1, 1);
        foreach (var (y, expected) in new[] { (-300, false), (-55, true), (-300, false), (0, true) })
        {
            camera.Position = new Vector3(0, y, 0);
            manager.Update(new Dictionary<MetaHash, YmapFile> { [1] = ymap }, camera, 0);
            Assert.Equal([parent], manager.VisibleLeaves);
            Assert.Equal(expected, manager.PrefetchEntities.Contains(child));
        }
    }
}
