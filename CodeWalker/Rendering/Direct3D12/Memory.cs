using System;
using System.Collections.Generic;
using System.Threading;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>CPU-side descriptors, copied into the shader-visible ring or into the command list when used.</summary>
    internal sealed class DescriptorPool(D12.ID3D12Device device, D12.DescriptorHeapType type) : IDisposable
    {
        private const int HeapSize = 1024;

        private readonly Lock poolLock = new();
        private readonly List<D12.ID3D12DescriptorHeap> heaps = [];
        private readonly Stack<nuint> free = new();
        private readonly uint increment = device.GetDescriptorHandleIncrementSize(type);

        public D12.CpuDescriptorHandle Allocate()
        {
            lock (poolLock)
            {
                if (free.Count == 0)
                {
                    var heap = device.CreateDescriptorHeap(new D12.DescriptorHeapDescription(type, HeapSize, D12.DescriptorHeapFlags.None, 0));
                    heaps.Add(heap);
                    var start = heap.GetCPUDescriptorHandleForHeapStart().Ptr;
                    for (var i = HeapSize - 1; i >= 0; i--)
                    {
                        free.Push(start + (nuint)i * increment);
                    }
                }
                return new D12.CpuDescriptorHandle { Ptr = free.Pop() };
            }
        }

        public void Free(D12.CpuDescriptorHandle handle)
        {
            lock (poolLock)
            {
                free.Push(handle.Ptr);
            }
        }

        public void Dispose()
        {
            foreach (var heap in heaps)
            {
                heap.Dispose();
            }
            heaps.Clear();
            free.Clear();
        }
    }

    /// <summary>One mapped upload buffer that is filled front to back and reused once the GPU has read it.</summary>
    internal sealed unsafe class UploadPage : IDisposable
    {
        public readonly D12.ID3D12Resource Resource;
        public readonly byte* Data;
        public readonly ulong Address;
        public readonly long Size;
        public long Used;
        public ulong Fence;

        /// <summary>Copies out of this page that no command list contains yet.</summary>
        public int Pending;

        /// <param name="behind">Memory that belongs to the page, but is never given out.</param>
        public UploadPage(Device device, long size, int behind = 0)
        {
            Size = size;
            Resource = device.CreateNativeBuffer(size + behind, D12.HeapType.Upload, D12.ResourceFlags.None, D12.ResourceStates.GenericRead);
            void* data = null;
            Resource.Map(0, &data).CheckError();
            Data = (byte*)data;
            Address = Resource.GPUVirtualAddress;
        }

        public void Dispose()
        {
            Resource.Dispose();
        }
    }

    /// <summary>
    /// Constant data for the draws being recorded. It grows by whole pages, so running out in the middle of a frame
    /// costs an allocation and never overwrites what an earlier draw refers to.
    /// </summary>
    internal sealed unsafe class UploadRing(Device device, long pageSize) : IDisposable
    {
        // Where a shader uses an index, WARP reads up to 64 KB from the start of the constants for the lanes that are switched
        // off, and the device is lost when that ends behind the last page.
        private const int ReadAhead = 65536;

        private readonly Queue<UploadPage> retired = new();
        private readonly Stack<UploadPage> free = new();
        private UploadPage? page;

        public int PageCount { get; private set; }
        public long BytesInSubmission { get; private set; }

        public byte* Allocate(int size, out ulong address)
        {
            var current = page;
            if (current == null || current.Used + size > current.Size)
            {
                current = NextPage(size);
            }
            var offset = current.Used;
            current.Used = offset + ((size + 255) & ~255);
            address = current.Address + (ulong)offset;
            return current.Data + offset;
        }

        private UploadPage NextPage(int size)
        {
            if (page != null)
            {
                BytesInSubmission += page.Size;
                page.Fence = device.CurrentFence;
                retired.Enqueue(page);
                page = null;
            }
            Reclaim();
            if (size > pageSize)
            {
                PageCount++;
                page = new UploadPage(device, (size + 0xFFFFL) & ~0xFFFFL, ReadAhead);
            }
            else if (!free.TryPop(out page))
            {
                PageCount++;
                page = new UploadPage(device, pageSize, ReadAhead);
            }
            return page;
        }

        private void Reclaim()
        {
            while (retired.TryPeek(out var oldest) && device.IsComplete(oldest.Fence))
            {
                retired.Dequeue();
                oldest.Used = 0;
                if (oldest.Size == pageSize)
                {
                    free.Push(oldest);
                }
                else
                {
                    PageCount--;
                    oldest.Dispose();
                }
            }
        }

        /// <summary>Called after each submission: gives back the memory of a spike once it is over.</summary>
        public void Trim()
        {
            BytesInSubmission = 0;
            Reclaim();
            if (free.Count > 4 + retired.Count * 2)
            {
                PageCount--;
                free.Pop().Dispose();
            }
        }

        public void Dispose()
        {
            page?.Dispose();
            page = null;
            foreach (var item in retired)
            {
                item.Dispose();
            }
            retired.Clear();
            foreach (var item in free)
            {
                item.Dispose();
            }
            free.Clear();
            PageCount = 0;
        }
    }

    internal readonly unsafe struct StagingRange(UploadPage page, long offset)
    {
        public readonly UploadPage Page = page;
        public readonly long Offset = offset;
        public byte* Data => Page.Data + Offset;
    }

    /// <summary>Memory for initial data and texture updates. Any thread may fill it.</summary>
    internal sealed class StagingMemory(Device device, long pageSize) : IDisposable
    {
        private readonly Lock stagingLock = new();
        private readonly List<UploadPage> retired = [];
        private readonly Stack<UploadPage> free = new();
        private UploadPage? page;

        public int PageCount { get; private set; }

        /// <summary>Every range must be given back with <see cref="Recorded"/> once its copy is in a command list.</summary>
        public StagingRange Allocate(long size)
        {
            lock (stagingLock)
            {
                if (size > pageSize / 2)
                {
                    PageCount++;
                    var dedicated = new UploadPage(device, (size + 0xFFFF) & ~0xFFFFL) { Pending = 1 };
                    dedicated.Used = dedicated.Size;
                    return new StagingRange(dedicated, 0);
                }
                if (page == null || page.Used + size > page.Size)
                {
                    var full = page;
                    if (!free.TryPop(out page))
                    {
                        PageCount++;
                        page = new UploadPage(device, pageSize);
                    }
                    if (full is { Pending: 0 })
                    {
                        retired.Add(full);
                    }
                }
                var offset = page.Used;
                page.Used = offset + ((size + 511) & ~511L);
                page.Pending++;
                return new StagingRange(page, offset);
            }
        }

        /// <summary>The copy out of the range is part of the submission with this fence value, or was abandoned.</summary>
        public void Recorded(in StagingRange range, ulong fence)
        {
            lock (stagingLock)
            {
                var source = range.Page;
                source.Fence = Math.Max(source.Fence, fence);
                if (--source.Pending == 0 && source != page)
                {
                    retired.Add(source);
                }
            }
        }

        public void Trim()
        {
            lock (stagingLock)
            {
                for (var i = retired.Count - 1; i >= 0; i--)
                {
                    var candidate = retired[i];
                    if (!device.IsComplete(candidate.Fence))
                    {
                        continue;
                    }
                    retired.RemoveAt(i);
                    if (candidate.Size == pageSize && free.Count < 4)
                    {
                        candidate.Used = 0;
                        candidate.Fence = 0;
                        free.Push(candidate);
                    }
                    else
                    {
                        PageCount--;
                        device.FreeLater(candidate);
                    }
                }
            }
        }

        public void Dispose()
        {
            page?.Dispose();
            page = null;
            foreach (var item in retired)
            {
                item.Dispose();
            }
            retired.Clear();
            foreach (var item in free)
            {
                item.Dispose();
            }
            free.Clear();
            PageCount = 0;
        }
    }

    internal sealed unsafe class BufferBlock : IDisposable
    {
        public readonly D12.ID3D12Resource Resource;
        public readonly ulong Address;
        public readonly byte* Data;
        public readonly long Size;
        public readonly List<(long Offset, long Size)> Free;

        public BufferBlock(Device device, long size, D12.HeapType heapType)
        {
            Size = size;
            Free = [(0, size)];
            var upload = heapType == D12.HeapType.Upload;
            Resource = device.CreateNativeBuffer(size, heapType, D12.ResourceFlags.None, upload ? D12.ResourceStates.GenericRead : D12.ResourceStates.Common);
            Address = Resource.GPUVirtualAddress;
            if (upload)
            {
                void* data = null;
                Resource.Map(0, &data).CheckError();
                Data = (byte*)data;
            }
        }

        public void Dispose()
        {
            Resource.Dispose();
        }
    }

    internal readonly struct BufferRange(BufferBlock block, long offset, long size)
    {
        public readonly BufferBlock Block = block;
        public readonly long Offset = offset;
        public readonly long Size = size;
        public ulong Address => Block.Address + (ulong)Offset;
    }

    /// <summary>
    /// Places the many small vertex, index and structured buffers inside large ones: a resource of its own would
    /// take at least 64 KB each. Any thread may allocate; ranges come back when the GPU is done with them.
    /// </summary>
    internal sealed class BufferHeap(Device device, D12.HeapType heapType, long blockSize) : IDisposable
    {
        private readonly Lock heapLock = new();
        private readonly List<BufferBlock> blocks = [];

        public int BlockCount
        {
            get
            {
                lock (heapLock)
                {
                    return blocks.Count;
                }
            }
        }

        /// <param name="alignment">Need not be a power of two: structured buffers start at a multiple of their stride.</param>
        public BufferRange Allocate(long size, long alignment)
        {
            size = Math.Max(size, 1);
            size = (size + 15) & ~15L;
            lock (heapLock)
            {
                if (size <= blockSize / 2)
                {
                    foreach (var block in blocks)
                    {
                        if (TryAllocate(block, size, alignment, out var range))
                        {
                            return range;
                        }
                    }
                }
                var added = new BufferBlock(device, size <= blockSize / 2 ? blockSize : (size + 0xFFFF) & ~0xFFFFL, heapType);
                blocks.Add(added);
                if (!TryAllocate(added, size, alignment, out var first))
                {
                    throw new InvalidOperationException("A new buffer block is too small for the buffer it was made for.");
                }
                return first;
            }
        }

        private static bool TryAllocate(BufferBlock block, long size, long alignment, out BufferRange range)
        {
            var free = block.Free;
            for (var i = 0; i < free.Count; i++)
            {
                var (offset, available) = free[i];
                var start = (offset + alignment - 1) / alignment * alignment;
                var end = start + size;
                if (end > offset + available)
                {
                    continue;
                }
                var tail = offset + available - end;
                if (start > offset)
                {
                    free[i] = (offset, start - offset);
                    if (tail > 0)
                    {
                        free.Insert(i + 1, (end, tail));
                    }
                }
                else if (tail > 0)
                {
                    free[i] = (end, tail);
                }
                else
                {
                    free.RemoveAt(i);
                }
                range = new BufferRange(block, start, size);
                return true;
            }
            range = default;
            return false;
        }

        public void Free(in BufferRange range)
        {
            lock (heapLock)
            {
                var block = range.Block;
                if (!blocks.Contains(block))
                {
                    return;
                }
                var free = block.Free;
                var low = 0;
                var high = free.Count;
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (free[middle].Offset < range.Offset)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle;
                    }
                }
                var start = range.Offset;
                var end = range.Offset + range.Size;
                if (low < free.Count && free[low].Offset == end)
                {
                    end += free[low].Size;
                    free.RemoveAt(low);
                }
                if (low > 0 && free[low - 1].Offset + free[low - 1].Size == start)
                {
                    start = free[low - 1].Offset;
                    free.RemoveAt(--low);
                }
                free.Insert(low, (start, end - start));

                // One empty block stays, so that loading and unloading a single model does not recreate it each time.
                if (end - start == block.Size && (block.Size != blockSize || HasOtherEmptyBlock(block)))
                {
                    blocks.Remove(block);
                    block.Dispose();
                }
            }
        }

        private bool HasOtherEmptyBlock(BufferBlock block)
        {
            foreach (var other in blocks)
            {
                if (other != block && other.Size == blockSize && other.Free.Count == 1 && other.Free[0].Size == blockSize)
                {
                    return true;
                }
            }
            return false;
        }

        public void Dispose()
        {
            lock (heapLock)
            {
                foreach (var block in blocks)
                {
                    block.Dispose();
                }
                blocks.Clear();
            }
        }
    }
}
