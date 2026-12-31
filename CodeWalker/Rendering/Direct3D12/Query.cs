using System;
using System.Collections.Generic;
using System.Threading;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>GPU timestamps. Each query has a fixed place in the heap and in the buffer the results are read from.</summary>
    internal sealed unsafe class TimestampHeap : IDisposable
    {
        private const int Capacity = 4096;

        private readonly D12.ID3D12QueryHeap heap;
        private readonly D12.ID3D12Resource results;
        private readonly ulong* data;
        private readonly Lock slotLock = new();
        private readonly Stack<int> slots = new();

        public readonly long Frequency;

        public TimestampHeap(Device device)
        {
            heap = device.Native.CreateQueryHeap<D12.ID3D12QueryHeap>(new D12.QueryHeapDescription(D12.QueryHeapType.Timestamp, Capacity, 0));
            results = device.CreateNativeBuffer(Capacity * sizeof(ulong), D12.HeapType.Readback, D12.ResourceFlags.None, D12.ResourceStates.CopyDest);
            void* mapped = null;
            results.Map(0, &mapped).CheckError();
            data = (ulong*)mapped;
            for (var slot = Capacity - 1; slot >= 0; slot--)
            {
                slots.Push(slot);
            }
            device.Queue.GetTimestampFrequency(out var frequency).CheckError();
            Frequency = (long)frequency;
        }

        public int Allocate()
        {
            lock (slotLock)
            {
                return slots.TryPop(out var slot) ? slot : throw new InvalidOperationException($"More than {Capacity} timestamp queries exist at once.");
            }
        }

        public void Free(int slot)
        {
            lock (slotLock)
            {
                slots.Push(slot);
            }
        }

        public ulong Read(int slot)
        {
            return data[slot];
        }

        public void Record(D12.ID3D12GraphicsCommandList commands, int slot)
        {
            commands.EndQuery(heap, D12.QueryType.Timestamp, (uint)slot);
        }

        public void Resolve(D12.ID3D12GraphicsCommandList commands, int slot)
        {
            commands.ResolveQueryData(heap, D12.QueryType.Timestamp, (uint)slot, 1, results, (ulong)slot * sizeof(ulong));
        }

        public void Dispose()
        {
            results.Dispose();
            heap.Dispose();
        }
    }

    internal sealed class QueryCore : DeviceObject
    {
        public readonly QueryType Type;
        public readonly int Slot;

        /// <summary>Submission that writes the latest result, or 0 when the query was never ended.</summary>
        public ulong EndedIn;

        public QueryCore(Device device, QueryType type) : base(device)
        {
            Type = type;
            Slot = type == QueryType.Timestamp ? device.Timestamps.Allocate() : -1;
            device.Track(this);
        }

        public override void Destroy()
        {
            if (Slot >= 0)
            {
                Device.Timestamps.Free(Slot);
            }
        }
    }

    public sealed class Query : DeviceChild
    {
        internal QueryCore Core { get; }

        public Query(Device device, QueryDescription description) : base(device)
        {
            if (description.Type is not (QueryType.Timestamp or QueryType.TimestampDisjoint))
            {
                throw new NotSupportedException($"{description.Type} queries are not supported.");
            }
            Core = new QueryCore(device, description.Type);
        }

        private protected override void ReleaseCore()
        {
            Core.Release();
        }
    }
}
