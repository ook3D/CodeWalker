using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using CodeWalker.GameFiles;

namespace CodeWalker.Rendering
{
    /// <summary>An entity that the GPU can pick: one in the LOD hierarchy, or inside an interior.</summary>
    internal sealed class SceneNode(WorldTree tree, YmapEntityDef entity, Interior? interior) : IWorldObserver
    {
        public readonly WorldTree Tree = tree;
        public readonly YmapEntityDef Entity = entity;

        // the LOD hierarchy, as it was when the entity was added
        public SceneNode? Parent;
        public SceneNode? FirstChild;
        public SceneNode? LastChild;
        public SceneNode? Previous;
        public SceneNode? Next;
        public int Children;
        public bool IsRoot;

        /// <summary>The interior that the entity is in. Those have no place in the hierarchy.</summary>
        public readonly Interior? Interior = interior;
        /// <summary>What is inside of the entity, once that was in view.</summary>
        public Interior? Contents;

        // the drawing order
        public OrderPage? Page;
        public int Index;

        /// <summary>The CPU has to know whether this is visible.</summary>
        public bool Special;
        /// <summary>How many of the entities below are special.</summary>
        public int SpecialBelow;
        public int SpecialIndex = -1;
        public int IncompleteIndex = -1;

        // rows on the GPU
        public int Slot = -1;
        public ArchetypeNode? Archetype;
        /// <summary>Place among the users of the archetype.</summary>
        public int UserIndex;

        /// <summary>Waits for its rows to be made again.</summary>
        public bool IsDirty;
        private int reported;

        public void Changed()
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
            {
                Tree.Report(this);
            }
        }

        /// <summary>From now on changes are reported again. Has to come before looking at the entity.</summary>
        public void Heard()
        {
            Interlocked.Exchange(ref reported, 0);
        }
    }

    /// <summary>What entities have in common that are of the same archetype.</summary>
    internal sealed class ArchetypeNode(WorldTree tree, Archetype archetype) : IWorldObserver
    {
        public readonly WorldTree Tree = tree;
        public readonly Archetype Archetype = archetype;
        public readonly List<SceneNode> Users = [];
        /// <summary>Row on the GPU.</summary>
        public int Slot = -1;

        /// <summary>What it looks like, or null as long as that cannot be drawn. See Renderer.GetArchetypeRenderable.</summary>
        public Renderable? Renderable;
        public GpuModel? Model;
        /// <summary>The CPU has to know which entities of it are visible.</summary>
        public bool IsSpecial;
        /// <summary>Frame in which the renderer was asked last for the model.</summary>
        public int LastFrame = -1;
        /// <summary>Nothing of the model or its textures is still to be loaded.</summary>
        public bool IsSettled;
        /// <summary>Waits for its row to be made again.</summary>
        public bool IsDirty;
        private int reported;

        public void Changed()
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
            {
                Tree.Report(this);
            }
        }

        /// <summary>As for <see cref="SceneNode"/>.</summary>
        public void Heard()
        {
            Interlocked.Exchange(ref reported, 0);
        }
    }

    /// <summary>The entities inside of an interior, in the order in which they are drawn.</summary>
    internal sealed class Interior(SceneNode owner, DrawOrder order)
    {
        public readonly SceneNode Owner = owner;
        public readonly DrawOrder Order = order;
        public readonly List<SceneNode> Nodes = [];
        public readonly List<SceneNode> Specials = [];
        /// <summary>Frame in which it was drawn last.</summary>
        public int LastFrame = -1;
        /// <summary>Something about the interior was changed, so that others may be in it now.</summary>
        public bool IsDirty;
    }

    /// <summary>
    /// The LOD hierarchy of a world view, as <see cref="RenderLodManager"/> builds it, in a form that can be sent to the GPU
    /// bit by bit. Follows the manager and does nothing in a frame in which no entity came, left or changed.
    /// </summary>
    internal sealed class WorldTree
    {
        /// <summary>Steps from an entity up to its root that the GPU takes.</summary>
        public const int MaximumDepth = 16;

        private readonly ConcurrentQueue<IWorldObserver> reports = new();
        private readonly HashSet<SceneNode> orphans = [];
        private readonly HashSet<SceneNode> parents = [];
        private readonly Func<int> createPage;
        private readonly Action<OrderPage> deletePage;

        private bool changed;

        /// <summary>Changes when a page comes or goes.</summary>
        public int PagesVersion { get; private set; }

        /// <summary>Pages whose rows have to be made again.</summary>
        public readonly List<OrderPage> ChangedPages = [];
        /// <summary>Nodes whose rows have to be made again.</summary>
        public readonly List<SceneNode> Dirty = [];
        /// <summary>Roots that are special or have something special below them.</summary>
        public readonly List<SceneNode> SpecialRoots = [];
        /// <summary>Entities that have fewer children than the map says.</summary>
        public readonly List<SceneNode> Incomplete = [];

        /// <summary>The drawing order of what is in the hierarchy.</summary>
        public readonly DrawOrder Order;

        /// <summary>For tests: how many roots were looked at to find the places of new ones.</summary>
        internal int Searched { get; private set; }

        /// <summary>Entities in the hierarchy.</summary>
        public int Count { get; private set; }

        /// <summary>
        /// The hierarchy is not a tree: an entity is in there twice, or belongs to another view as well. The CPU has to pick
        /// what is drawn then.
        /// </summary>
        public bool IsIrregular { get; private set; }

        public event Action<SceneNode>? Added;
        public event Action<SceneNode>? Removed;

        public WorldTree(Func<int> createPage, Action<OrderPage> deletePage)
        {
            this.createPage = createPage;
            this.deletePage = deletePage;
            Order = new DrawOrder(this);
        }

        // ---- reports of changes ----

        /// <summary>May be called by any thread.</summary>
        public void Report(IWorldObserver what)
        {
            reports.Enqueue(what);
        }

        public bool TryGetReport(out IWorldObserver what)
        {
            return reports.TryDequeue(out what!);
        }

        public void Touch(SceneNode node)
        {
            if (!node.IsDirty)
            {
                node.IsDirty = true;
                Dirty.Add(node);
            }
        }

        public void Touch(OrderPage page)
        {
            if (!page.Changed)
            {
                page.Changed = true;
                ChangedPages.Add(page);
            }
        }

        public OrderPage CreatePage(DrawOrder order)
        {
            PagesVersion++;
            return new OrderPage(order, createPage());
        }

        public void DeletePage(OrderPage page)
        {
            PagesVersion++;
            deletePage(page);
        }

        // ---- the hierarchy ----

        public SceneNode? Find(YmapEntityDef? entity)
        {
            return entity?.Observer is SceneNode node && node.Tree == this ? node : null;
        }

        /// <summary>
        /// Adds roots that the manager has added, and all that is below them by now. One after the other in their order, so that
        /// what comes before a root is there already.
        /// </summary>
        public void AddRoots(List<YmapEntityDef> added, RootEntities roots)
        {
            roots.Sort(added);
            YmapEntityDef? last = null; // of those before
            YmapEntityDef? found = null; // the last one up to there that is in the tree
            foreach (var entity in added)
            {
                if (Find(entity) != null)
                {
                    continue;
                }
                var previous = roots.GetPrevious(entity);
                Searched++;
                while (previous != null && previous != last && Find(previous) == null) // could not be added
                {
                    previous = roots.GetPrevious(previous);
                    Searched++;
                }
                if (previous == last)
                {
                    previous = found;
                }
                Place(entity, null, previous == null ? null : GetLast(Find(previous)!), 0);
                last = entity;
                found = Find(entity) != null ? entity : previous;
            }
        }

        /// <summary>Adds an entity that the manager has added below another one, and all that is below it by now.</summary>
        public void Add(YmapEntityDef entity)
        {
            if (Find(entity) != null)
            {
                return;
            }
            if (Find(entity.Parent) is { Interior: null } parent)
            {
                var depth = 1;
                for (var above = parent.Parent; above != null; above = above.Parent)
                {
                    depth++;
                }
                Place(entity, parent, GetLast(parent), depth);
            }
        }

        private static SceneNode GetLast(SceneNode node)
        {
            while (node.LastChild != null)
            {
                node = node.LastChild;
            }
            return node;
        }

        /// <returns>The last entity added.</returns>
        private SceneNode? Place(YmapEntityDef entity, SceneNode? parent, SceneNode? after, int depth)
        {
            if (entity.Observer != null || depth > MaximumDepth)
            {
                IsIrregular = true;
                return after;
            }
            var node = new SceneNode(this, entity, null) { Parent = parent, IsRoot = parent == null };
            if (parent != null)
            {
                node.Previous = parent.LastChild;
                if (parent.LastChild == null)
                {
                    parent.FirstChild = node;
                }
                else
                {
                    parent.LastChild.Next = node;
                }
                parent.LastChild = node;
                parent.Children++;
                parents.Add(parent);
                Touch(parent);
            }
            Order.InsertAfter(after, node);
            Count++;
            changed = true;
            entity.Observer = node;
            Touch(node);
            Added?.Invoke(node);
            after = node;
            if (entity.LodManagerChildren != null)
            {
                foreach (var child in entity.LodManagerChildren)
                {
                    after = Place(child, node, after, depth + 1);
                }
            }
            return after;
        }

        /// <summary>Has to be called when the manager removes an entity. What is below it has to follow.</summary>
        public void Remove(YmapEntityDef entity)
        {
            if (Find(entity) is not { Interior: null } node)
            {
                return;
            }
            for (var child = node.FirstChild; child != null;)
            {
                var next = child.Next;
                (child.Parent, child.Previous, child.Next) = (null, null, null);
                orphans.Add(child);
                child = next;
            }
            changed = true;
            Empty(node);
            orphans.Remove(node);
            parents.Remove(node);
            var specials = node.SpecialBelow + (node.Special ? 1 : 0);
            (node.FirstChild, node.LastChild, node.Children, node.SpecialBelow, node.Special) = (null, null, 0, 0, false);
            if (node.SpecialIndex >= 0)
            {
                RemoveSpecial(SpecialRoots, node);
            }
            SetIncomplete(node, false);
            if (node.Parent is { } parent)
            {
                CountSpecials(parent, -specials);
                if (node.Previous == null)
                {
                    parent.FirstChild = node.Next;
                }
                else
                {
                    node.Previous.Next = node.Next;
                }
                if (node.Next == null)
                {
                    parent.LastChild = node.Previous;
                }
                else
                {
                    node.Next.Previous = node.Previous;
                }
                parent.Children--;
                parents.Add(parent);
                Touch(parent);
                (node.Parent, node.Previous, node.Next) = (null, null, null);
            }
            Order.Remove(node);
            Count--;
            entity.Observer = null;
            Removed?.Invoke(node);
        }

        /// <summary>Has to be called when the manager has removed and added all it wants to.</summary>
        public void EndUpdate(RenderLodManager manager)
        {
            foreach (var parent in parents)
            {
                IsIrregular |= parent.Children != (parent.Entity.LodManagerChildren?.Count ?? 0);
            }
            parents.Clear();
            IsIrregular |= orphans.Count > 0;
            if (IsIrregular && changed)
            {
                Rebuild(manager);
            }
            changed = false;
        }

        public void Rebuild(RenderLodManager manager)
        {
            Clear();
            foreach (var root in manager.RootEntities)
            {
                Place(root, null, Order.Last == null ? null : GetLast(Order.Last), 0);
            }
            foreach (var parent in parents)
            {
                IsIrregular |= parent.Children != (parent.Entity.LodManagerChildren?.Count ?? 0);
            }
            parents.Clear();
        }

        private static SceneNode? GetLast(OrderPage page)
        {
            return Array.FindLast(page.Nodes, node => node != null);
        }

        public void Clear()
        {
            for (var page = Order.First; page != null; page = page.Next)
            {
                foreach (var node in page.Nodes)
                {
                    if (node != null)
                    {
                        Empty(node);
                        node.Entity.Observer = null;
                        (node.Special, node.SpecialIndex, node.IncompleteIndex) = (false, -1, -1);
                        Removed?.Invoke(node);
                    }
                }
            }
            Order.Clear();
            SpecialRoots.Clear();
            Incomplete.Clear();
            orphans.Clear();
            parents.Clear();
            Count = 0;
            IsIrregular = false;
        }

        // ---- special entities ----

        public void SetSpecial(SceneNode node, bool special)
        {
            if (node.Special == special)
            {
                return;
            }
            node.Special = special;
            if (node.Interior != null)
            {
                if (special)
                {
                    AddSpecial(node.Interior.Specials, node);
                }
                else
                {
                    RemoveSpecial(node.Interior.Specials, node);
                }
                return;
            }
            if (node.Parent != null)
            {
                CountSpecials(node.Parent, special ? 1 : -1);
            }
            else
            {
                UpdateRoot(node);
            }
        }

        private void CountSpecials(SceneNode node, int change)
        {
            if (change == 0)
            {
                return;
            }
            while (true)
            {
                node.SpecialBelow += change;
                if (node.Parent == null)
                {
                    UpdateRoot(node);
                    return;
                }
                node = node.Parent;
            }
        }

        private void UpdateRoot(SceneNode node)
        {
            var listed = node.IsRoot && (node.Special || node.SpecialBelow > 0);
            if (listed && node.SpecialIndex < 0)
            {
                AddSpecial(SpecialRoots, node);
            }
            else if (!listed && node.SpecialIndex >= 0)
            {
                RemoveSpecial(SpecialRoots, node);
            }
        }

        private static void AddSpecial(List<SceneNode> list, SceneNode node)
        {
            node.SpecialIndex = list.Count;
            list.Add(node);
        }

        private static void RemoveSpecial(List<SceneNode> list, SceneNode node)
        {
            var last = list[^1];
            list[node.SpecialIndex] = last;
            last.SpecialIndex = node.SpecialIndex;
            node.SpecialIndex = -1;
            list.RemoveAt(list.Count - 1);
        }

        /// <summary>Has to be called for each node whose rows are made.</summary>
        public void UpdateIncomplete(SceneNode node)
        {
            SetIncomplete(node, node.Interior == null && node.Children < node.Entity._CEntityDef.numChildren);
        }

        private void SetIncomplete(SceneNode node, bool incomplete)
        {
            if (incomplete && node.IncompleteIndex < 0)
            {
                node.IncompleteIndex = Incomplete.Count;
                Incomplete.Add(node);
            }
            else if (!incomplete && node.IncompleteIndex >= 0)
            {
                var last = Incomplete[^1];
                Incomplete[node.IncompleteIndex] = last;
                last.IncompleteIndex = node.IncompleteIndex;
                node.IncompleteIndex = -1;
                Incomplete.RemoveAt(Incomplete.Count - 1);
            }
        }

        // ---- interiors ----

        /// <summary>The entities that are drawn when an interior is, in the same order as by the renderer.</summary>
        public static IEnumerable<YmapEntityDef> GetContents(YmapEntityDef owner)
        {
            if (owner.MloInstance is not { } instance)
            {
                yield break;
            }
            foreach (var entity in instance.Entities ?? [])
            {
                if (entity != null)
                {
                    yield return entity;
                }
            }
            foreach (var set in instance.EntitySets ?? [])
            {
                if (set is { VisibleOrForced: true, Entities: not null })
                {
                    foreach (var entity in set.Entities)
                    {
                        if (entity != null)
                        {
                            yield return entity;
                        }
                    }
                }
            }
        }

        /// <summary>Adds what is inside of an interior, or brings it up to date.</summary>
        /// <returns>False if that is not possible, because an entity is in there twice.</returns>
        public bool Fill(SceneNode owner)
        {
            if (owner.Contents is { } known)
            {
                known.IsDirty = false;
                using var contents = GetContents(owner.Entity).GetEnumerator();
                var same = true;
                foreach (var node in known.Nodes)
                {
                    same = same && contents.MoveNext() && contents.Current == node.Entity;
                }
                if (same && !contents.MoveNext())
                {
                    return true;
                }
                Empty(owner);
            }
            var interior = new Interior(owner, new DrawOrder(this));
            owner.Contents = interior;
            interior.Order.Reserve(); // for the interior itself
            foreach (var entity in GetContents(owner.Entity))
            {
                if (entity.Observer != null)
                {
                    IsIrregular = true;
                    Empty(owner);
                    return false;
                }
                var node = new SceneNode(this, entity, interior);
                interior.Nodes.Add(node);
                interior.Order.Append(node);
                entity.Observer = node;
                Touch(node);
                Added?.Invoke(node);
            }
            return true;
        }

        public void Empty(SceneNode owner)
        {
            if (owner.Contents is not { } interior)
            {
                return;
            }
            owner.Contents = null;
            foreach (var node in interior.Nodes)
            {
                node.Entity.Observer = null;
                (node.Special, node.SpecialIndex) = (false, -1);
                Removed?.Invoke(node);
            }
            interior.Order.Clear();
        }
    }
}
