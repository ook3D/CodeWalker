using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>The copy of the LOD hierarchy that is sent to the GPU has to have the same entities in the same order.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class WorldTreeTests
{
    private static YmapFile CreateMap(uint name, uint parent, YmapEntityDef[] entities)
    {
        return new YmapFile { Loaded = true, HasChanged = true, _CMapData = new CMapData { name = name, parent = parent }, AllEntities = entities };
    }

    private static YmapEntityDef Create(YmapFile? map, YmapEntityDef? parent)
    {
        var entity = new YmapEntityDef { Ymap = map, Parent = parent, LodDist = 100, ChildLodDist = 50, Lights = [] };
        if (parent != null)
        {
            parent._CEntityDef.numChildren++;
        }
        return entity;
    }

    /// <summary>In the order in which the renderer visits them.</summary>
    private static List<YmapEntityDef> Walk(RenderLodManager manager)
    {
        var result = new List<YmapEntityDef>();
        void Visit(YmapEntityDef entity)
        {
            result.Add(entity);
            foreach (var child in entity.LodManagerChildren ?? [])
            {
                Visit(child);
            }
        }
        foreach (var root in manager.RootEntities)
        {
            Visit(root);
        }
        return result;
    }

    private static List<SceneNode> Read(DrawOrder order)
    {
        var result = new List<SceneNode>();
        var pages = 0;
        for (var page = order.First; page != null; page = page.Next)
        {
            pages++;
            Assert.True(page.Next == null ? order.Last == page : page.Next.Previous == page);
            Assert.Equal(page.Nodes.Count(node => node != null), page.Count);
            for (var i = 0; i < OrderPage.Size; i++)
            {
                if (page.Nodes[i] is { } node)
                {
                    Assert.Equal((page, i), (node.Page, node.Index));
                    result.Add(node);
                }
            }
        }
        Assert.Equal(order.Pages, pages);
        return result;
    }

    private static void Check(WorldTree tree, RenderLodManager manager)
    {
        var expected = Walk(manager);
        var nodes = Read(tree.Order);
        Assert.Equal(expected, nodes.Select(node => node.Entity));
        Assert.Equal(expected.Count, tree.Count);
        var special = 0;
        foreach (var node in nodes)
        {
            Assert.Same(node, node.Entity.Observer);
            Assert.Same(node, tree.Find(node.Entity));
            Assert.Same(node.Entity.Parent, node.Parent?.Entity);
            Assert.Equal(node.Parent == null, node.IsRoot);
            var children = new List<YmapEntityDef>();
            for (var child = node.FirstChild; child != null; child = child.Next)
            {
                Assert.Same(node, child.Parent);
                Assert.Same(child, child.Next == null ? node.LastChild : child.Next.Previous);
                children.Add(child.Entity);
            }
            Assert.Equal(node.Entity.LodManagerChildren ?? [], children);
            Assert.Equal(children.Count, node.Children);
            Assert.Equal(CountSpecials(node), node.SpecialBelow);
            Assert.Equal(node.IsRoot && (node.Special || node.SpecialBelow > 0), node.SpecialIndex >= 0);
            special += node.SpecialIndex >= 0 ? 1 : 0;
        }
        Assert.Equal(special, tree.SpecialRoots.Count);
        Assert.All(tree.SpecialRoots, (node, i) => Assert.Equal(i, node.SpecialIndex));

        static int CountSpecials(SceneNode node)
        {
            var count = 0;
            for (var child = node.FirstChild; child != null; child = child.Next)
            {
                count += CountSpecials(child) + (child.Special ? 1 : 0);
            }
            return count;
        }
    }

    [Fact]
    public void RootsKeepTheOrderOfADictionary()
    {
        var random = new Random(1);
        var roots = new RootEntities();
        var expected = new Dictionary<YmapEntityDef, int>();
        var entities = Enumerable.Range(0, 400).Select(_ => new YmapEntityDef()).ToArray();
        for (var round = 0; round < 20000; round++)
        {
            var entity = entities[random.Next(round % 4000 < 2000 ? 400 : 30)];
            if (random.Next(2) == 0)
            {
                roots.Add(entity);
                expected[entity] = 0;
            }
            else
            {
                Assert.Equal(expected.Remove(entity), roots.Remove(entity));
            }
            if (round % 5000 == 4999)
            {
                roots.Clear();
                expected.Clear();
            }
            if (round % 50 == 0)
            {
                Assert.Equal(expected.Keys, roots);
                Assert.Equal(expected.Count, roots.Count);
                YmapEntityDef? previous = null;
                foreach (var root in roots)
                {
                    Assert.Same(previous, roots.GetPrevious(root));
                    Assert.True(roots.Contains(root));
                    previous = root;
                }
            }
        }
    }

    /// <summary>Maps in three levels whose entities hang on each other across the maps, that come and go in any order.</summary>
    [Fact]
    public void FollowsTheLodManager()
    {
        var random = new Random(2);
        var free = new Stack<int>();
        var pages = 0;
        var tree = new WorldTree(() => free.TryPop(out var slot) ? slot : pages++, page => free.Push(page.Slot));
        var manager = new RenderLodManager { Tree = tree };
        var camera = new Camera(1, 1, 1);
        var all = new Dictionary<uint, YmapFile>();
        YmapFile Create(uint name)
        {
            // 1-3 have no parent, the others one of a lower number
            var parentName = name <= 3 ? 0 : name <= 9 ? (name - 1) % 3 + 1 : (name - 1) % 6 + 4;
            var parent = parentName == 0 ? null : all[parentName];
            var map = CreateMap(name, parentName, []);
            var entities = new List<YmapEntityDef>();
            for (var i = random.Next(4) == 0 ? random.Next(900) : random.Next(60); i >= 0; i--)
            {
                YmapEntityDef? above = null;
                if (random.Next(3) > 0)
                {
                    var from = parent != null && random.Next(2) == 0 ? parent.AllEntities! : [.. entities];
                    above = from.Length == 0 ? null : from[random.Next(from.Length)];
                }
                entities.Add(WorldTreeTests.Create(map, above));
            }
            map.AllEntities = [.. entities];
            map.Parent = parent;
            return map;
        }
        for (uint name = 1; name <= 18; name++)
        {
            all.Add(name, Create(name));
        }
        var most = 0;
        for (var round = 0; round < 400; round++)
        {
            for (var i = random.Next(4); i > 0; i--)
            {
                // read again, with all that hangs on it
                var name = (uint)random.Next(1, 19);
                var renewed = new HashSet<uint> { name };
                for (uint other = 1; other <= 18; other++)
                {
                    if (renewed.Contains(other) || renewed.Contains(all[other]._CMapData.parent))
                    {
                        renewed.Add(other);
                        all[other] = Create(other);
                    }
                }
            }
            var visible = new Dictionary<MetaHash, YmapFile>();
            foreach (var map in all.Values.OrderBy(_ => random.Next()))
            {
                if (random.Next(5) > 0)
                {
                    visible.Add(map._CMapData.name, map);
                }
            }
            var shown = visible.Values.Intersect(manager.CurrentYmaps.Values).ToArray();
            if (random.Next(3) == 0 && shown.Length > 0)
            {
                var map = shown[random.Next(shown.Length)];
                // an entity is added and another one deleted in the editor
                map.LodManagerOldEntities = map.AllEntities;
                var parents = all.Values.SelectMany(other => other.AllEntities!).Select(child => child.Parent).ToHashSet();
                var last = map.AllEntities!.LastOrDefault(entity => entity.LodManagerChildren == null && !parents.Contains(entity));
                map.AllEntities = [.. map.AllEntities!.Where(entity => entity != last), WorldTreeTests.Create(map, null)];
                map.LodManagerUpdate = true;
            }
            foreach (var node in Read(tree.Order).Where(_ => random.Next(20) == 0))
            {
                tree.SetSpecial(node, !node.Special);
            }
            manager.Update(visible, camera, 0);
            Assert.False(tree.IsIrregular);
            Check(tree, manager);
            most = Math.Max(most, tree.Count);
            if (round == 200)
            {
                manager.Tree = null;
                tree.Clear();
                Assert.All(all.Values.SelectMany(map => map.AllEntities!), entity => Assert.Null(entity.Observer));
                manager.Tree = tree; // as when the device was lost
                Check(tree, manager);
            }
            var used = pages - free.Count;
            Assert.Equal(used, tree.Order.Pages);
            Assert.InRange(used, tree.Count / OrderPage.Size, tree.Count / 20 + 30);
        }
        Assert.InRange(most, 1000, 10000);
        manager.Update([], camera, 0);
        Check(tree, manager);
        Assert.Equal((0, 0), (tree.Count, tree.Order.Pages));
        Assert.Equal(pages, free.Count);
        Assert.All(all.Values.SelectMany(map => map.AllEntities!), entity => Assert.Null(entity.Observer));
    }

    /// <summary>Maps that come back get the places that were left last, so the first of their roots goes behind all others.</summary>
    [Fact]
    public void ManyRootsAreAddedInOnePass()
    {
        const int Count = 5000;
        var pages = 0;
        var tree = new WorldTree(() => pages++, _ => { });
        var manager = new RenderLodManager { Tree = tree };
        var camera = new Camera(1, 1, 1);
        YmapFile Create(uint name, int count)
        {
            var map = CreateMap(name, 0, []);
            map.AllEntities = [.. Enumerable.Range(0, count).Select(_ => WorldTreeTests.Create(map, null))];
            return map;
        }
        Dictionary<MetaHash, YmapFile> all = new() { [1] = Create(1, 300), [2] = Create(2, Count), [3] = Create(3, 300) };
        manager.Update(all, camera, 0);
        Check(tree, manager);
        for (var i = 0; i < 3; i++)
        {
            manager.Update(all.Where(map => map.Key != 2).ToDictionary(), camera, 0);
            Check(tree, manager);
            var before = tree.Searched;
            manager.Update(all, camera, 0);
            Check(tree, manager);
            Assert.InRange(tree.Searched - before, 1, 3 * Count);
        }

        // the same if none of them can be added, as they belong to another view
        var other = new WorldTree(() => 0, _ => { });
        var otherManager = new RenderLodManager { Tree = other };
        otherManager.Update(all, camera, 0);
        Assert.True(other.IsIrregular);
        Assert.InRange(other.Searched, 1, 3 * (Count + 600));
    }

    [Fact]
    public void NoticesWhatIsNoTree()
    {
        var tree = new WorldTree(() => 0, _ => { });
        var manager = new RenderLodManager { Tree = tree };
        var camera = new Camera(1, 1, 1);
        var map = CreateMap(1, 0, []);
        var parent = Create(map, null);
        var child = Create(map, parent);
        map.AllEntities = [parent, child, child];
        manager.Update(new() { [1] = map }, camera, 0);
        Assert.True(tree.IsIrregular);
        manager.Update(new() { [1] = map }, camera, 0);
        Assert.True(tree.IsIrregular);
        map.LodManagerOldEntities = map.AllEntities;
        map.AllEntities = [parent, child];
        map.LodManagerUpdate = true;
        manager.Update(new() { [1] = map }, camera, 0);
        Assert.False(tree.IsIrregular);
        Check(tree, manager);

        // another view has the same map
        var other = new WorldTree(() => 0, _ => { });
        var otherManager = new RenderLodManager { Tree = other };
        otherManager.RootEntities.Add(parent);
        other.Rebuild(otherManager);
        Assert.True(other.IsIrregular);
        Assert.Same(tree.Find(parent), parent.Observer);
        other.Clear();
        Assert.Same(tree.Find(parent), parent.Observer);
        Check(tree, manager);
    }

    [Fact]
    public void KnowsWhatIsInsideOfAnInterior()
    {
        var tree = new WorldTree(() => 0, _ => { });
        var manager = new RenderLodManager { Tree = tree };
        var map = CreateMap(1, 0, []);
        var owner = Create(map, null);
        var instance = new MloInstanceData(owner, null);
        owner.IsMlo = true;
        owner.MloInstance = instance;
        map.AllEntities = [owner];
        instance.Entities = [.. Enumerable.Range(0, 600).Select(_ => new YmapEntityDef { MloParent = owner })];
        var set = new MloInstanceEntitySet(new MCMloEntitySet(), instance) { Entities = [new YmapEntityDef(), new YmapEntityDef()] };
        instance.EntitySets = [set];
        manager.Update(new() { [1] = map }, new Camera(1, 1, 1), 0);
        var node = tree.Find(owner)!;
        while (tree.TryGetReport(out var report))
        {
            ((SceneNode)report).Heard();
        }

        void CheckContents(params IEnumerable<YmapEntityDef> expected)
        {
            Assert.True(tree.Fill(node));
            Assert.Equal(expected, Read(node.Contents!.Order).Select(inside => inside.Entity));
            Assert.Null(node.Contents.Order.First!.Nodes[0]);
            Assert.All(node.Contents.Nodes, inside => Assert.Same(inside, inside.Entity.Observer));
        }
        void AssertReported(YmapEntityDef entity)
        {
            Assert.True(tree.TryGetReport(out var report));
            Assert.Same(entity.Observer, report);
            ((SceneNode)report).Heard();
            Assert.False(tree.TryGetReport(out _));
        }
        CheckContents(instance.Entities);
        var contents = node.Contents;
        tree.SetSpecial(contents!.Nodes[5], true);
        Assert.Equal([contents.Nodes[5]], contents.Specials);
        Assert.Empty(tree.SpecialRoots);
        CheckContents(instance.Entities);
        Assert.Same(contents, node.Contents);
        set.Visible = true;
        AssertReported(owner);
        CheckContents([.. instance.Entities, .. set.Entities]);
        set.AddEntity(new YmapEntityDef());
        AssertReported(owner);
        CheckContents([.. instance.Entities, .. set.Entities]);
        var gone = instance.Entities[3];
        instance.Entities = [.. instance.Entities.Where(entity => entity != gone)];
        AssertReported(owner);
        CheckContents([.. instance.Entities, .. set.Entities]);
        Assert.Null(gone.Observer);
        instance.Entities[7].Position = Vector3.One;
        AssertReported(instance.Entities[7]);
        manager.Update([], new Camera(1, 1, 1), 0);
        Assert.All(instance.Entities, entity => Assert.Null(entity.Observer));
        Assert.Equal(0, tree.Order.Pages);
    }
}
