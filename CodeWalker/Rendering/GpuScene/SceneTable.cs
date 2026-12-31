using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.Rendering.Direct3D12;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// Rows that stay where they are in a buffer on the GPU. The copy here is the real one; only the rows that changed
    /// are sent, once per frame.
    /// </summary>
    internal sealed class SceneTable<T> : IDisposable where T : unmanaged
    {
        private readonly Device device;
        private readonly int maximum;
        private readonly SlotAllocator? slots;
        private readonly List<int> changed = [];
        private readonly List<(int Offset, int Size)> ranges = [];
        private T[] rows;
        private ulong[] marked;
        private Buffer? buffer;
        private int placed;

        public SlotAllocator Slots => slots ?? throw new InvalidOperationException("The rows of this table are only placed.");
        public int Capacity => rows.Length;

        /// <summary>Rows in use are all below this.</summary>
        public int Count => slots?.HighWater ?? placed;
        public int Used => Slots.Used;
        public ReadOnlySpan<T> Rows => rows.AsSpan(0, Count);
        public long MemoryUse => buffer?.Description.SizeInBytes ?? 0;

        /// <summary>As of the last <see cref="Upload"/>.</summary>
        public Buffer Buffer => buffer ?? throw new InvalidOperationException("The table was not uploaded yet.");

        /// <param name="shared">The slots of another table, whose rows this one adds to. Place its rows with <see cref="Place"/>.</param>
        public SceneTable(Device device, int capacity, int maximum, SlotAllocator? shared = null)
        {
            this.device = device;
            this.maximum = maximum;
            slots = shared ?? new SlotAllocator(device, maximum);
            rows = new T[capacity];
            marked = new ulong[(capacity + 63) / 64];
        }

        private SceneTable(Device device, int capacity, int maximum)
        {
            this.device = device;
            this.maximum = maximum;
            rows = new T[capacity];
            marked = new ulong[(capacity + 63) / 64];
        }

        /// <summary>A table whose rows somebody else finds places for, see <see cref="Place"/>.</summary>
        public static SceneTable<T> CreatePlaced(Device device, int capacity, int maximum)
        {
            return new SceneTable<T>(device, capacity, maximum);
        }

        public int Add(in T row)
        {
            var slot = Slots.Allocate();
            if (slot < 0)
            {
                throw new InvalidOperationException($"The world has more than {maximum} rows for the {typeof(T).Name} table.");
            }
            Place(slot, row);
            return slot;
        }

        /// <summary>Writes a row that may be new.</summary>
        public void Place(int slot, in T row)
        {
            if (slot >= maximum)
            {
                throw new InvalidOperationException($"The world has more than {maximum} rows for the {typeof(T).Name} table.");
            }
            Grow(slot + 1);
            placed = Math.Max(placed, slot + 1);
            rows[slot] = row;
            Mark(slot);
        }

        private void Grow(int count)
        {
            if (count > rows.Length)
            {
                Array.Resize(ref rows, (int)Math.Min(maximum, Math.Max(rows.Length * 2L, count)));
                Array.Resize(ref marked, (rows.Length + 63) / 64);
            }
        }

        /// <summary>Costs next to nothing when the row is the same as before.</summary>
        public void Set(int slot, in T row)
        {
            if (!MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in row)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in rows[slot]))))
            {
                rows[slot] = row;
                Mark(slot);
            }
        }

        /// <param name="empty">What the row says from now on.</param>
        public void Remove(int slot, in T empty)
        {
            Set(slot, empty);
            Slots.Free(slot);
        }

        private void Mark(int slot)
        {
            ref var word = ref marked[slot >> 6];
            var bit = 1UL << (slot & 63);
            if ((word & bit) == 0)
            {
                word |= bit;
                changed.Add(slot);
            }
        }

        /// <summary>Brings the buffer up to date, or replaces it if the table has grown.</summary>
        public void Upload(DeviceContext context)
        {
            Grow(Count); // others may have taken slots that they share with this table
            var size = Unsafe.SizeOf<T>();
            if (buffer == null || buffer.Description.SizeInBytes != rows.Length * size)
            {
                buffer?.Dispose();
                buffer = null;
                buffer = new Buffer(device, checked(rows.Length * size), ResourceUsage.Default, BindFlags.UnorderedAccess | BindFlags.ShaderResource, CpuAccessFlags.None,
                    ResourceOptionFlags.BufferStructured, size);
                if (Count > 0)
                {
                    context.UpdateRanges(buffer, MemoryMarshal.AsBytes(rows.AsSpan()), [(0, Count * size)]);
                }
            }
            else if (changed.Count > 0)
            {
                changed.Sort();
                ranges.Clear();
                var first = changed[0];
                var last = first;
                foreach (var slot in changed)
                {
                    if (slot > last + 1)
                    {
                        ranges.Add((first * size, (last + 1 - first) * size));
                        first = slot;
                    }
                    last = slot;
                }
                ranges.Add((first * size, (last + 1 - first) * size));
                context.UpdateRanges(buffer, MemoryMarshal.AsBytes(rows.AsSpan()), CollectionsMarshal.AsSpan(ranges));
            }
            foreach (var slot in changed)
            {
                marked[slot >> 6] = 0;
            }
            changed.Clear();
        }

        public void Dispose()
        {
            buffer?.Dispose();
            buffer = null;
        }
    }

    /// <summary>Places in a list for a number of entries that may grow, always a power of two.</summary>
    internal sealed class RangeAllocator
    {
        private readonly Stack<int>[] free = new Stack<int>[32];

        public int HighWater { get; private set; }

        public int Allocate(int capacity)
        {
            if (free[BitOperations.Log2((uint)capacity)] is { Count: > 0 } ranges)
            {
                return ranges.Pop();
            }
            var first = HighWater;
            HighWater = checked(first + capacity);
            return first;
        }

        public void Free(int first, int capacity)
        {
            (free[BitOperations.Log2((uint)capacity)] ??= new Stack<int>()).Push(first);
        }
    }
}
