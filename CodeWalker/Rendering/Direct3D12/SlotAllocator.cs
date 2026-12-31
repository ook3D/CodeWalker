using System.Collections.Generic;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// Hands out places in a table that the GPU reads. A place that was freed is taken again only after the commands
    /// that could still refer to it have finished.
    /// </summary>
    internal sealed class SlotAllocator(Device device, int maximum)
    {
        private readonly Queue<(ulong Fence, int Slot)> freed = new();

        /// <summary>Every slot handed out so far is below this.</summary>
        public int HighWater { get; private set; }
        public int Used { get; private set; }

        /// <returns>-1 when all are taken.</returns>
        public int Allocate()
        {
            int slot;
            if (freed.TryPeek(out var oldest) && device.IsComplete(oldest.Fence))
            {
                slot = freed.Dequeue().Slot;
            }
            else if (HighWater < maximum)
            {
                slot = HighWater++;
            }
            else
            {
                return -1;
            }
            Used++;
            return slot;
        }

        public void Free(int slot)
        {
            freed.Enqueue((device.CurrentFence, slot));
            Used--;
        }
    }
}
