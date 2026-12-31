using System;
using System.Collections.Generic;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// The shader-visible heap that descriptor tables are written to, used as a ring. When the GPU has not freed
    /// enough of it, it is replaced by a larger one, and at the largest size the CPU waits.
    /// Models come back every frame with the same textures, and finding their table again is several times cheaper than
    /// writing it, so the ring remembers what it holds. Positions count up for ever; modulo the size they are places
    /// in the heap.
    /// </summary>
    internal sealed class DescriptorRing : IDisposable
    {
        // The most a heap may hold on resource binding tier 1.
        public const int MaximumSize = 1_000_000;

        private const int BucketCount = 1 << 16;

        private readonly Device device;
        private readonly int maximum;
        private readonly Queue<(ulong Fence, long Oldest)> submissions = new();
        private readonly long[] buckets = new long[BucketCount];
        private ulong[] contents = [];
        private D12.ID3D12DescriptorHeap heap;
        private nuint cpuStart;
        private ulong gpuStart;
        private long head;
        private long tail;

        /// <summary>The first position that the commands being recorded refer to.</summary>
        private long oldest;

        /// <summary>The first descriptors of the heap may belong to something else. What they hold is kept in another heap.</summary>
        private D12.ID3D12DescriptorHeap? reservedCopies;
        private int reserved;

        public readonly uint Increment;

        /// <summary>Descriptors in the ring, without the reserved ones.</summary>
        public int Size { get; private set; }
        public D12.ID3D12DescriptorHeap Heap => heap;

        public DescriptorRing(Device device, int size, int maximum)
        {
            this.device = device;
            this.maximum = maximum;
            Increment = device.Native.GetDescriptorHandleIncrementSize(D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
            heap = Create(size);
        }

        private D12.ID3D12DescriptorHeap Create(int size)
        {
            var created = device.Native.CreateDescriptorHeap(new D12.DescriptorHeapDescription(
                D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, (uint)(reserved + size), D12.DescriptorHeapFlags.ShaderVisible, 0));
            if (reservedCopies != null)
            {
                device.Native.CopyDescriptorsSimple((uint)reserved, created.GetCPUDescriptorHandleForHeapStart(), reservedCopies.GetCPUDescriptorHandleForHeapStart(),
                    D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
            }
            Size = size;
            cpuStart = created.GetCPUDescriptorHandleForHeapStart().Ptr + (nuint)reserved * Increment;
            gpuStart = created.GetGPUDescriptorHandleForHeapStart().Ptr + (ulong)reserved * Increment;
            contents = new ulong[size];
            Array.Fill(buckets, -1);
            head = 0;
            tail = 0;
            oldest = 0;
            submissions.Clear();
            return created;
        }

        /// <summary>Puts these descriptors in front of the ring, now and whenever the heap is replaced. Replaces it.</summary>
        public void Reserve(D12.ID3D12DescriptorHeap copies, int count)
        {
            if (reservedCopies != null)
            {
                throw new InvalidOperationException("The descriptor heap has a reserved part already.");
            }
            reservedCopies = copies;
            reserved = count;
            device.RetireNative(heap);
            heap = Create(Math.Min(Size, Maximum));
        }

        private int Maximum => Math.Min(maximum, MaximumSize - reserved);

        public D12.CpuDescriptorHandle GetReserved(int index)
        {
            return new D12.CpuDescriptorHandle { Ptr = cpuStart - (nuint)(reserved - index) * Increment };
        }

        /// <summary>
        /// False when a draw with this many descriptors might not fit: grow the ring, or submit and wait, then go on.
        /// </summary>
        public bool HasRoom(int count)
        {
            // twice the count, because an allocation may skip that much to stay in one piece at the end of the heap
            if (head + count * 2 - tail <= Size)
            {
                return true;
            }
            Reclaim();
            return head + count * 2 - tail <= Size;
        }

        /// <summary>Looks for a table with these descriptors, given by the ids of what they show.</summary>
        public bool TryFind(ReadOnlySpan<ulong> wanted, out D12.GpuDescriptorHandle gpu)
        {
            var position = buckets[GetBucket(wanted)];
            // Tables from the older half are written again, or the ring could never move past one that is always in use.
            if (position >= 0 && head - position <= Size / 2)
            {
                var place = (int)(position % Size);
                if (place + wanted.Length <= Size && contents.AsSpan(place, wanted.Length).SequenceEqual(wanted))
                {
                    oldest = Math.Min(oldest, position);
                    tail = Math.Min(tail, position);
                    gpu = new D12.GpuDescriptorHandle { Ptr = gpuStart + (ulong)place * Increment };
                    return true;
                }
            }
            gpu = default;
            return false;
        }

        private static int GetBucket(ReadOnlySpan<ulong> wanted)
        {
            var hash = 14695981039346656037;
            foreach (var id in wanted)
            {
                hash = (hash ^ id) * 1099511628211;
            }
            return (int)((hash ^ (hash >> 32)) & (BucketCount - 1));
        }

        /// <param name="ids">What the table will show, to find it again, or nothing.</param>
        public void Allocate(int count, ReadOnlySpan<ulong> ids, out D12.CpuDescriptorHandle cpu, out D12.GpuDescriptorHandle gpu)
        {
            var position = (int)(head % Size);
            if (position + count > Size)
            {
                head += Size - position;
                position = 0;
            }
            if (head + count - tail > Size)
            {
                throw new InvalidOperationException("The descriptor ring ran over. HasRoom has to be asked before each draw.");
            }
            contents.AsSpan(position, count).Clear();
            if (!ids.IsEmpty)
            {
                ids.CopyTo(contents.AsSpan(position));
                buckets[GetBucket(ids)] = head;
            }
            head += count;
            cpu = new D12.CpuDescriptorHandle { Ptr = cpuStart + (nuint)position * Increment };
            gpu = new D12.GpuDescriptorHandle { Ptr = gpuStart + (ulong)position * Increment };
        }

        private void Reclaim()
        {
            var finished = false;
            while (submissions.TryPeek(out var first) && device.IsComplete(first.Fence))
            {
                submissions.Dequeue();
                finished = true;
            }
            if (finished)
            {
                // A later submission may refer to a table that an earlier one wrote.
                tail = oldest;
                foreach (var submission in submissions)
                {
                    tail = Math.Min(tail, submission.Oldest);
                }
            }
        }

        /// <returns>False at the largest size.</returns>
        public bool TryGrow()
        {
            if (Size >= Maximum)
            {
                return false;
            }
            device.RetireNative(heap);
            heap = Create((int)Math.Min(Maximum, Size * 2L));
            return true;
        }

        public void Submitted(ulong fence)
        {
            submissions.Enqueue((fence, oldest));
            oldest = head;
        }

        public void Dispose()
        {
            heap.Dispose();
        }
    }

    /// <summary>
    /// Sampler tables by the samplers in them. The renderer uses a few combinations over and over, and a sampler heap
    /// holds only 2048 descriptors, so tables are written once and kept.
    /// </summary>
    internal sealed class SamplerTables : IDisposable
    {
        private const int HeapSize = 2048;

        private readonly Device device;
        private readonly uint increment;
        private readonly int capacity;
        private readonly Dictionary<ulong, D12.GpuDescriptorHandle> tables = [];
        private D12.ID3D12DescriptorHeap heap;

        public D12.ID3D12DescriptorHeap Heap => heap;
        public int Count => tables.Count;

        public SamplerTables(Device device, int capacity = HeapSize / RootLayout.Samplers)
        {
            this.device = device;
            this.capacity = capacity;
            increment = device.Native.GetDescriptorHandleIncrementSize(D12.DescriptorHeapType.Sampler);
            heap = Create();
        }

        private D12.ID3D12DescriptorHeap Create()
        {
            return device.Native.CreateDescriptorHeap(new D12.DescriptorHeapDescription(D12.DescriptorHeapType.Sampler,
                (uint)(capacity * RootLayout.Samplers), D12.DescriptorHeapFlags.ShaderVisible, 0));
        }

        /// <param name="replaced">The heap was full and is a new one now: every table has to be set again.</param>
        public D12.GpuDescriptorHandle Get(ReadOnlySpan<SamplerCore?> samplers, out bool replaced)
        {
            replaced = false;
            ulong key = 0;
            for (var i = 0; i < RootLayout.Samplers; i++)
            {
                key |= (ulong)(uint)(samplers[i]?.Id ?? 0) << (16 * i);
            }
            if (tables.TryGetValue(key, out var table))
            {
                return table;
            }
            if (tables.Count == capacity)
            {
                device.RetireNative(heap);
                heap = Create();
                tables.Clear();
                replaced = true;
            }
            var first = tables.Count * RootLayout.Samplers;
            var cpu = heap.GetCPUDescriptorHandleForHeapStart().Ptr + (nuint)first * increment;
            for (var i = 0; i < RootLayout.Samplers; i++)
            {
                var sampler = samplers[i] ?? device.DefaultSampler;
                var description = sampler.Description;
                device.Native.CreateSampler(ref description, new D12.CpuDescriptorHandle { Ptr = cpu + (nuint)i * increment });
            }
            table = new D12.GpuDescriptorHandle { Ptr = heap.GetGPUDescriptorHandleForHeapStart().Ptr + (ulong)first * increment };
            tables.Add(key, table);
            return table;
        }

        public void Dispose()
        {
            heap.Dispose();
        }
    }
}
