using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;
using Matrix = SharpDX.Matrix;
using Vector3 = SharpDX.Vector3;

namespace CodeWalker.Rendering
{
    internal enum WorldStep
    {
        Begin,
        Lists,
        Choose,
        Occlusion,
        Chosen,
        Shadows,
        Draw,
    }

    // What the GPU does in each frame: it decides what is shown, lists the meshes of that in the drawing order, and sorts
    // them by the batch that draws them. The lists of a batch are cut where the CPU draws something in between.
    internal sealed partial class GpuWorld
    {
        // as in GpuWorld.hlsli and GpuWorldResetCS.hlsl
        private const int ResultLost = 0;
        private const int ResultDraws = 1;
        private const int ResultHidden = 2;
        private const int ResultOccluders = 3;
        private const int ResultNeeded = 16;
        private const int ResultWords = MaximumArchetypes / 32;
        private const int ResultSoon = ResultNeeded + ResultWords;
        private const int ResultCount = ResultSoon + ResultWords;

        /// <summary>Bits of the state of a node that the CPU has decided.</summary>
        public const uint Decided = 32;
        public const uint DecidedIn = 64;
        public const uint DecidedOpen = 128;

        public const int MaximumLists = 4095;
        public const int MaximumItems = GpuSorter.MaximumKeys;
        private const long MaximumCommands = 1L << 21;

        /// <summary>What is drawn before the world and after it. In between these there are the places of the entities.</summary>
        public const int KeyBefore = -1;
        public const int KeyAfter = int.MaxValue;
        /// <summary>Added to the place of a child for what its parent draws there.</summary>
        public const int KeyParent = 2;

        private readonly GpuCompute compute;
        private readonly GpuSorter sorter;
        private readonly ReadbackRing readback;
        private readonly IndirectShader resetShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldResetCS");
        private readonly IndirectShader pickShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldPickCS");
        private readonly IndirectShader itemShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldItemsCS");
        private readonly IndirectShader commandShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldCommandsCS");
        private readonly IndirectShader shadowCullShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldShadowCullCS");
        private readonly IndirectShader shadowRangeShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldShadowRangeCS");

        private Buffer? state;
        private Buffer? firstChildren;
        private Buffer? listCounts;
        private Buffer? listStarts;
        private Buffer? results;
        private Buffer? pageCounts;
        private Buffer? items;
        private Buffer? keys;
        private Buffer? spareKeys;
        private Buffer? commands;
        private Buffer? bounds;

        // of the frame
        private readonly List<OrderPage> framePages = [];
        private readonly List<(uint Slot, uint Bits)> decided = [];
        private readonly List<ListRow> lists = [];
        private readonly List<uint> splits = [];
        private BatchRow[] batchRows = [];
        private uint[] pageSlots = [];
        private int mainPages;
        private int seenPages = -1;
        private int itemCapacity;
        private int commandCount;
        private WorldFrameRow frame;

        // what came back
        private readonly uint[] result = new uint[ResultCount];

        /// <summary>A bit for each archetype that the GPU has shown, or wanted to show, some frames ago.</summary>
        public ReadOnlySpan<uint> Needed => result.AsSpan(ResultNeeded, ResultWords);
        /// <summary>The same for those that will be needed if the camera moves on.</summary>
        public ReadOnlySpan<uint> Soon => result.AsSpan(ResultSoon, ResultWords);
        /// <summary>Changes when the two above do.</summary>
        public int NeedsVersion { get; private set; }
        /// <summary>Meshes drawn, some frames ago. Those that are hidden by others do not count.</summary>
        public int DrawnMeshes => (int)result[ResultDraws];
        /// <summary>Meshes that would have been drawn at the same time if nothing were in front of them.</summary>
        public int HiddenMeshes => (int)result[ResultHidden];
        /// <summary>Meshes that were looked behind.</summary>
        public int Occluders => (int)result[ResultOccluders];

        /// <summary>For tests: called before each step, and may throw.</summary>
        internal Action<WorldStep>? AtStep;
        /// <summary>For tests: what comes back from the GPU is not looked at yet.</summary>
        internal bool HoldsResults;

        internal Buffer? ListCounts => listCounts;
        internal Buffer? Commands => commands;
        internal Buffer? Items => items;
        internal Buffer? Results => results;
        internal IReadOnlyList<ListRow> Lists => lists;

        public long MemoryUse => nodes.MemoryUse + pages.MemoryUse + archetypes.MemoryUse + parts.MemoryUse + sorter.MemoryUse + SizeOf(state) + SizeOf(firstChildren) + SizeOf(listCounts)
            + SizeOf(listStarts) + SizeOf(results) + SizeOf(pageCounts) + SizeOf(items) + SizeOf(keys) + SizeOf(spareKeys) + SizeOf(commands) + SizeOf(bounds) + OcclusionMemory;

        private static long SizeOf(Buffer? buffer)
        {
            return buffer?.Description.SizeInBytes ?? 0;
        }

        /// <summary>What an archetype is that the GPU speaks of, unless it is gone already.</summary>
        public ArchetypeNode? GetArchetype(int slot)
        {
            return slot < archetypeOwners.Length ? archetypeOwners[slot] : null;
        }

        /// <summary>Looks whether something has come back from the GPU.</summary>
        public void ReadResults()
        {
            var read = scratch.AsSpan();
            if (HoldsResults || !readback.TryRead(MemoryMarshal.AsBytes(read)))
            {
                return;
            }
            var changed = !read[ResultNeeded..].SequenceEqual(result.AsSpan(ResultNeeded));
            read.CopyTo(result);
            if (changed)
            {
                NeedsVersion++;
            }
            if (result[ResultLost] != 0)
            {
                throw new InvalidOperationException($"{result[ResultLost]} meshes had no room in the lists of the GPU.");
            }
        }
        private readonly uint[] scratch = new uint[ResultCount];

        // ---- the order of the frame ----

        /// <summary>In the drawing order: the hierarchy, and then each interior in view.</summary>
        public IReadOnlyList<OrderPage> FramePages => framePages;

        /// <summary>Gives the pages their places in the frame: first those of the hierarchy.</summary>
        public void BeginPages()
        {
            UpdatePages();
            framePages.Clear();
            for (var page = Tree.Order.First; page != null; page = page.Next)
            {
                Add(page);
            }
            mainPages = framePages.Count;
            decided.Clear();
        }

        private void UpdatePages()
        {
            foreach (var page in Tree.ChangedPages)
            {
                page.Changed = false;
                page.Parts = null;
                page.Bounds = null;
                partsVersion++;
                if (page.Removed)
                {
                    continue;
                }
                PageRow row = default;
                for (var i = 0; i < OrderPage.Size; i++)
                {
                    row[i] = page.Nodes[i] is { } node ? (uint)node.Slot : NodeRow.None;
                }
                pages.Set(page.Slot, row);
            }
            Tree.ChangedPages.Clear();
            if (seenPages != Tree.PagesVersion)
            {
                seenPages = Tree.PagesVersion;
                partsVersion++;
            }
        }

        /// <summary>Adds what is inside of an interior after all others.</summary>
        public void AddPages(Interior interior)
        {
            UpdatePages();
            for (var page = interior.Order.First; page != null; page = page.Next)
            {
                Add(page);
            }
        }

        /// <summary>Takes back the calls of <see cref="AddPages"/> and <see cref="Decide"/>.</summary>
        public void ClearChoice()
        {
            framePages.RemoveRange(mainPages, framePages.Count - mainPages);
            decided.Clear();
        }

        private void Add(OrderPage page)
        {
            page.Ordinal = framePages.Count;
            framePages.Add(page);
        }

        /// <summary>Where something is in the drawing order.</summary>
        public static int GetKey(SceneNode node)
        {
            return ((node.Page!.Ordinal * OrderPage.Size) + node.Index) * 4;
        }

        /// <summary>Of the interior itself, which comes before what is inside.</summary>
        public static int GetKey(Interior interior)
        {
            return interior.Order.First!.Ordinal * OrderPage.Size * 4;
        }

        /// <summary>What the CPU has found out about an entity in the hierarchy, so that the GPU comes to the same result.</summary>
        public void Decide(SceneNode node, bool isIn, bool isOpen)
        {
            decided.Add(((uint)node.Slot, Decided | (isIn ? DecidedIn : 0) | (isOpen ? DecidedOpen : 0)));
        }

        public void SetFrame(in WorldFrameRow row)
        {
            frame = row;
        }

        // ---- lists ----

        /// <summary>
        /// Makes a list for what each batch draws of the world, or several if the CPU draws something in between. Nothing may
        /// be added to the batches afterwards.
        /// </summary>
        /// <returns>False if that is too much for the GPU.</returns>
        public bool BuildLists(List<ShaderRenderBucket> buckets)
        {
            AtStep?.Invoke(WorldStep.Lists);
            lists.Clear();
            splits.Clear();
            if (batchRows.Length < batches)
            {
                batchRows = new BatchRow[Math.Max(batches, batchRows.Length * 2)];
            }
            Array.Clear(batchRows);
            var total = 0L;
            foreach (var bucket in buckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    if (batch.WorldIndex >= 0 && batch.Resident > 0)
                    {
                        total = BuildLists(batch, total);
                    }
                }
            }
            commandCount = (int)Math.Min(total, MaximumCommands + 1);
            itemCapacity = (int)Math.Min(((long)residentParts + 255) & ~255L, MaximumItems + 256L);
            return lists.Count <= MaximumLists && total <= MaximumCommands && itemCapacity <= MaximumItems && framePages.Count <= MaximumPages;
        }

        private long BuildLists(ShaderBatch batch, long total)
        {
            ref var row = ref batchRows[batch.WorldIndex];
            row.FirstList = lists.Count;
            row.FirstSplit = splits.Count;
            var count = batch.Geometries.Count;
            var before = 0;
            while (before < count && batch.Keys[before] < 0)
            {
                before++;
            }
            var after = KeyBefore;
            while (true)
            {
                var key = before < count ? batch.Keys[before] : KeyAfter;
                var capacity = after == KeyBefore && key == KeyAfter ? batch.Resident : Math.Min(batch.Resident, CountParts(batch, after, key));
                if (capacity > 0)
                {
                    batch.Runs.Add(new DrawRun { Before = before, First = lists.Count, Count = capacity, Shape = batch.WorldShape!, After = after });
                }
                lists.Add(new ListRow { First = (int)Math.Min(total, MaximumCommands), Capacity = capacity });
                total += capacity;
                if (key == KeyAfter)
                {
                    return total;
                }
                splits.Add((uint)key);
                row.Splits++;
                after = key;
                while (before < count && batch.Keys[before] == key)
                {
                    before++;
                }
            }
        }

        /// <summary>How many meshes there can be at most between two places.</summary>
        private int CountParts(ShaderBatch batch, int first, int last)
        {
            var from = first == KeyBefore ? 0 : first / (OrderPage.Size * 4);
            var to = last == KeyAfter ? framePages.Count : Math.Min(last / (OrderPage.Size * 4) + 1, framePages.Count);
            if (batch.PagePartsVersion != partsVersion)
            {
                batch.PagePartsVersion = partsVersion;
                if (batch.PageParts.Length < mainPages + 1)
                {
                    batch.PageParts = new int[Math.Max(mainPages + 1, batch.PageParts.Length * 2)];
                }
                var sum = 0;
                for (var i = 0; i < mainPages; i++)
                {
                    batch.PageParts[i] = sum;
                    sum += CountParts(framePages[i], batch);
                }
                batch.PageParts[mainPages] = sum;
            }
            var result = 0;
            if (from < mainPages)
            {
                result = batch.PageParts[Math.Min(to, mainPages)] - batch.PageParts[from];
            }
            for (var i = Math.Max(from, mainPages); i < to; i++)
            {
                result += CountParts(framePages[i], batch);
            }
            return result;
        }

        // ---- what the GPU does ----

        /// <summary>Lets the GPU pick what is drawn and write the commands for that.</summary>
        /// <param name="view">From where hidden meshes are left out, or null if all are drawn.</param>
        public void Choose(DeviceContext context, in OcclusionView? view = null)
        {
            AtStep?.Invoke(WorldStep.Choose);
            var occludes = view != null && BeginOcclusion(context, view.Value);
            try
            {
                compute.Begin(context);
                scene.UploadWorld(context);
                nodes.Upload(context);
                archetypes.Upload(context);
                parts.Upload(context);
                pages.Upload(context);
                Ensure(ref state, nodes.Capacity, sizeof(uint));
                Ensure(ref firstChildren, nodes.Capacity, sizeof(uint));
                Ensure(ref listCounts, MaximumLists + 1, sizeof(uint));
                Ensure(ref listStarts, MaximumLists + 1, sizeof(uint));
                Ensure(ref results, ResultCount, sizeof(uint));
                Ensure(ref pageCounts, framePages.Count + 1, sizeof(uint));
                Ensure(ref items, itemCapacity, Unsafe.SizeOf<ItemRow>());
                Ensure(ref keys, itemCapacity, sizeof(uint));
                Ensure(ref spareKeys, itemCapacity, sizeof(uint));
                Ensure(ref commands, commandCount, IndirectCommands.MaterialDrawStride);

                if (pageSlots.Length < framePages.Count)
                {
                    pageSlots = new uint[Math.Max(framePages.Count, pageSlots.Length * 2)];
                }
                for (var i = 0; i < framePages.Count; i++)
                {
                    pageSlots[i] = (uint)framePages[i].Slot;
                }
                var pageList = Write<uint>(context, pageSlots.AsSpan(0, framePages.Count));
                var decidedRows = Write<(uint, uint)>(context, CollectionsMarshal.AsSpan(decided));
                var batchTable = Write<BatchRow>(context, batchRows.AsSpan(0, batches));
                var splitTable = Write<uint>(context, CollectionsMarshal.AsSpan(splits));
                var listTable = Write<ListRow>(context, CollectionsMarshal.AsSpan(lists));
                frame.PageCount = framePages.Count;
                frame.NodeCount = nodes.Count;
                frame.ItemCapacity = itemCapacity;
                frame.ListCount = lists.Count;
                frame.Materials = scene.MaterialConstants.Buffer.BufferCore.Address;
                frame.MaterialSize = Unsafe.SizeOf<MaterialConstants>();
                frame.MeshCount = scene.Meshes.Count;
                var frameAddress = Write<WorldFrameRow>(context, new ReadOnlySpan<WorldFrameRow>(in frame));
                compute.SetFrame(frameAddress);

                Buffer?[] tables = [scene.Entities.Buffer, scene.EntityDraws.Buffer, nodes.Buffer, archetypes.Buffer, pages.Buffer];
                compute.SetResource(5, pageList);
                compute.SetResource(6, decidedRows);
                Buffer?[] written = [state, firstChildren, listCounts, listStarts, results];
                compute.Run(resetShader, Groups(Math.Max(nodes.Count, ResultCount), 256), 0, 0, 0, [], written);
                compute.Run(resetShader, Groups(decided.Count, 256), 1, (uint)decided.Count, 0, [], written);
                for (uint step = 0; step < 3; step++)
                {
                    compute.Run(pickShader, framePages.Count, step, 0, 0, tables, [state, firstChildren, results]);
                }
                compute.SetResource(7, batchTable);
                compute.SetResource(8, splitTable);
                tables = [.. tables, null, parts.Buffer];
                written = [state, firstChildren, pageCounts, items, keys, listCounts, listStarts, results];
                compute.Run(itemShader, framePages.Count + 1, 0, 0, 0, tables, written);
                sorter.Sum(pageCounts!, framePages.Count + 1);
                compute.Run(itemShader, framePages.Count + 1, 1, 0, 0, tables, written);
                if (occludes && lists.Count > 0)
                {
                    AtStep?.Invoke(WorldStep.Occlusion);
                    HideOccluded(context, view!.Value);
                    compute.SetFrame(frameAddress);
                }
                if (lists.Count > 0)
                {
                    sorter.Sum(listStarts!, lists.Count);
                }
                var bits = 32 - BitOperations.LeadingZeroCount((uint)lists.Count); // one more list for what was lost
                sorter.Sort(ref keys!, ref spareKeys!, pageCounts!, framePages.Count, itemCapacity, 20, bits);
                compute.SetResource(4, listTable);
                compute.Run(commandShader, Groups(itemCapacity, 64), (uint)framePages.Count, (uint)lists.Count, 0,
                    [items, keys, pageCounts, listStarts, null, scene.EntityDraws.Buffer, scene.Meshes.Buffer], [commands, results]);
            }
            finally
            {
                compute.End();
            }
            readback.Copy(results!, 0);
            AtStep?.Invoke(WorldStep.Chosen);
        }

        private static int Groups(int count, int size)
        {
            return (count + size - 1) / size;
        }

        private static ulong Write<T>(DeviceContext context, ReadOnlySpan<T> rows) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(rows);
            bytes.CopyTo(context.AllocateConstants(Math.Max(bytes.Length, 256), out var address));
            return address;
        }

        private void Ensure(ref Buffer? buffer, int count, int stride)
        {
            var size = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 256));
            if (buffer != null && buffer.Description.SizeInBytes >= (long)count * stride)
            {
                return;
            }
            buffer?.Dispose();
            buffer = null;
            buffer = GpuScene.CreateTable(device, size, stride);
        }

        /// <summary>Has to be called before the commands are drawn.</summary>
        public void RequireCommands(DeviceContext context)
        {
            context.RequireState(commands!, D12.ResourceStates.IndirectArgument);
            context.RequireState(listCounts!, D12.ResourceStates.IndirectArgument);
        }

        public void Draw(D12.ID3D12GraphicsCommandList list, in DrawRun run)
        {
            AtStep?.Invoke(WorldStep.Draw);
            list.ExecuteIndirect(device.Indirect.MaterialDraws, (uint)run.Count, commands!.BufferCore.Native!, (ulong)lists[run.First].First * IndirectCommands.MaterialDrawStride,
                listCounts!.BufferCore.Native!, (ulong)run.First * sizeof(uint));
        }

        // ---- shadows ----

        /// <summary>
        /// Finds out which of what is drawn casts a shadow into which cascade, and fits the depth of the cascades to that.
        /// </summary>
        /// <param name="list">Of explicit work that was begun already.</param>
        public void CullShadows(DeviceContext context, D12.ID3D12GraphicsCommandList list, Shadowmap shadowmap, Buffer counts, Buffer visible)
        {
            AtStep?.Invoke(WorldStep.Shadows);
            Ensure(ref bounds, 6, sizeof(uint));
            Span<uint> box = stackalloc uint[6];
            box[..3].Fill(uint.MaxValue);
            box[3..].Clear();
            if (shadowmap.CasterMin.X <= shadowmap.CasterMax.X)
            {
                for (var i = 0; i < 3; i++)
                {
                    box[i] = GetSortable(shadowmap.CasterMin[i]);
                    box[i + 3] = GetSortable(shadowmap.CasterMax[i]);
                }
            }
            context.UpdateRanges(bounds!, MemoryMarshal.AsBytes(box), [(0, 6 * sizeof(uint))]);
            var choice = new ChoiceRow
            {
                CameraPosition = frame.CameraPosition,
                MaximumDistance = shadowmap.maxShadowDistance,
                MapViewDist = (frame.Flags & WorldFrameRow.Map) != 0 ? frame.MapViewDist : -1,
                ItemCapacity = itemCapacity,
                TotalPlace = framePages.Count,
            };
            var range = shadowmap.GetRange();
            compute.Continue(context, list);
            try
            {
                compute.SetFrame(shadowmap.ConstantsAddress);
                compute.SetResource(5, Write<ChoiceRow>(context, new ReadOnlySpan<ChoiceRow>(in choice)));
                context.RequireState(shadowmap.GpuConstants!, D12.ResourceStates.VertexAndConstantBuffer);
                compute.Run(shadowCullShader, Groups(itemCapacity, 64), 0, 0, 0,
                    [scene.Entities.Buffer, items, scene.Meshes.Buffer, null, nodes.Buffer, null, pageCounts], [counts, visible, bounds]);
                compute.SetResource(0, Write<RangeRow>(context, new ReadOnlySpan<RangeRow>(in range)));
                compute.Run(shadowRangeShader, 1, 0, 0, 0, [], [bounds, shadowmap.GpuConstants]);
            }
            finally
            {
                compute.Pause();
            }
            context.RequireState(shadowmap.GpuConstants!, D12.ResourceStates.VertexAndConstantBuffer);
        }

        // as in GpuShadowBounds.hlsli
        private static uint GetSortable(float value)
        {
            var bits = BitConverter.SingleToUInt32Bits(value);
            return (bits & 0x80000000) != 0 ? ~bits : bits | 0x80000000;
        }

        private void DisposePasses()
        {
            sorter.Dispose();
            readback.Dispose();
            DisposeOcclusion();
            foreach (var buffer in new[] { state, firstChildren, listCounts, listStarts, results, pageCounts, items, keys, spareKeys, commands, bounds })
            {
                buffer?.Dispose();
            }
        }
    }
}
