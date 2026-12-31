using System;
using System.Collections.Generic;
using SharpDX;

namespace CodeWalker.Rendering
{
    /// <summary>Entities that follow each other in the drawing order, with free places in between.</summary>
    internal sealed class OrderPage(DrawOrder order, int slot)
    {
        public const int Size = 256;

        public readonly DrawOrder Order = order;
        /// <summary>Row of the page in the table on the GPU.</summary>
        public readonly int Slot = slot;
        public readonly SceneNode?[] Nodes = new SceneNode?[Size];
        public OrderPage? Previous;
        public OrderPage? Next;
        public int Count;

        /// <summary>Place among the pages of a frame, or -1.</summary>
        public int Ordinal = -1;
        /// <summary>The nodes changed since the page was last sent to the GPU.</summary>
        public bool Changed;
        public bool Removed;

        /// <summary>How many meshes of each batch can be drawn for what is in here, or null if this has to be counted again.</summary>
        public Dictionary<ShaderBatch, int>? Parts;

        /// <summary>Around the spheres in which the entities can be hit by the mouse, or null if this has to be found again.</summary>
        public BoundingBox? Bounds;
    }

    /// <summary>
    /// A list of entities in the order in which they are drawn, in pages, so that little moves when one comes or goes. A place
    /// is a page and an index in there.
    /// </summary>
    internal sealed class DrawOrder(WorldTree tree)
    {
        public OrderPage? First { get; private set; }
        public OrderPage? Last { get; private set; }
        public int Pages { get; private set; }

        public void InsertAfter(SceneNode? previous, SceneNode node)
        {
            var page = previous?.Page ?? First;
            var index = previous == null ? 0 : previous.Index + 1;
            if (page == null)
            {
                Place(AddPage(null), 0, node);
                return;
            }
            if (index == OrderPage.Size)
            {
                // most entities arrive in order, and fill the pages that way
                Place(page.Next is { } next && next.Nodes[0] == null ? next : AddPage(page), 0, node);
                return;
            }
            if (page.Count == OrderPage.Size)
            {
                Split(page, index); // what comes after this one will have room as well
            }
            if (page.Nodes[index] == null)
            {
                Place(page, index, node);
                return;
            }
            var free = index;
            while (free < OrderPage.Size && page.Nodes[free] != null)
            {
                free++;
            }
            if (free < OrderPage.Size)
            {
                for (; free > index; free--)
                {
                    Place(page, free, page.Nodes[free - 1]!);
                }
            }
            else
            {
                index--;
                free = index;
                while (page.Nodes[free] != null)
                {
                    free--;
                }
                for (; free < index; free++)
                {
                    Place(page, free, page.Nodes[free + 1]!);
                }
            }
            page.Nodes[index] = null;
            page.Count--;
            Place(page, index, node);
        }

        /// <summary>Leaves the first place of the list free.</summary>
        public void Reserve()
        {
            tree.Touch(AddPage(null)); // nothing may ever be added to it
        }

        public void Append(SceneNode node)
        {
            if (Last == null)
            {
                AddPage(null);
            }
            var index = OrderPage.Size;
            while (index > 0 && Last!.Nodes[index - 1] == null)
            {
                index--;
            }
            if (Last == First && index == 0)
            {
                index = 1; // see Reserve
            }
            Place(index == OrderPage.Size ? AddPage(Last) : Last!, index % OrderPage.Size, node);
        }

        public void Remove(SceneNode node)
        {
            var page = node.Page!;
            page.Nodes[node.Index] = null;
            page.Count--;
            node.Page = null;
            if (page.Count == 0)
            {
                RemovePage(page);
            }
            else
            {
                tree.Touch(page);
            }
        }

        public void Clear()
        {
            while (First != null)
            {
                foreach (var node in First.Nodes)
                {
                    if (node != null)
                    {
                        node.Page = null;
                    }
                }
                RemovePage(First);
            }
        }

        // Moving a node leaves the place where it was as it is.
        private void Place(OrderPage page, int index, SceneNode node)
        {
            if (page.Nodes[index] == null)
            {
                page.Count++;
            }
            page.Nodes[index] = node;
            node.Page = page;
            node.Index = index;
            tree.Touch(page);
        }

        private void Split(OrderPage page, int index)
        {
            var next = AddPage(page);
            for (var i = index; i < OrderPage.Size; i++)
            {
                Place(next, i, page.Nodes[i]!);
                page.Nodes[i] = null;
            }
            page.Count = index;
            tree.Touch(page);
        }

        private OrderPage AddPage(OrderPage? previous)
        {
            var page = tree.CreatePage(this);
            page.Previous = previous;
            page.Next = previous == null ? First : previous.Next;
            if (previous == null)
            {
                First = page;
            }
            else
            {
                previous.Next = page;
            }
            if (page.Next == null)
            {
                Last = page;
            }
            else
            {
                page.Next.Previous = page;
            }
            Pages++;
            return page;
        }

        private void RemovePage(OrderPage page)
        {
            if (page.Previous == null)
            {
                First = page.Next;
            }
            else
            {
                page.Previous.Next = page.Next;
            }
            if (page.Next == null)
            {
                Last = page.Previous;
            }
            else
            {
                page.Next.Previous = page.Previous;
            }
            Pages--;
            page.Removed = true;
            tree.DeletePage(page);
        }
    }
}
