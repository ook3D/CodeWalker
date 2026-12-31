using System;
using System.Collections.Generic;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// Brings a few bytes per frame back from the GPU without ever waiting for it: what arrives is some frames old, and
    /// a frame is left out when the GPU is too far behind.
    /// </summary>
    internal sealed class ReadbackRing(Device device, int size) : IDisposable
    {
        private const int Copies = 4;

        private readonly Queue<(ulong Fence, Buffer Buffer)> pending = new();
        private readonly Stack<Buffer> free = new();
        private int created;

        public int Pending => pending.Count;

        /// <returns>False if all copies are still on their way.</returns>
        public bool Copy(Buffer source, int offset)
        {
            if (!free.TryPop(out var target))
            {
                if (created == Copies)
                {
                    return false;
                }
                target = new Buffer(device, size, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None, 0);
                created++;
            }
            pending.Enqueue((device.CurrentFence, target));
            device.ImmediateContext.CopyRange(source, offset, target, size);
            return true;
        }

        /// <summary>Gives the newest copy that has arrived since the last call.</summary>
        public unsafe bool TryRead(Span<byte> data)
        {
            Buffer? newest = null;
            while (pending.TryPeek(out var oldest) && device.IsComplete(oldest.Fence))
            {
                if (newest != null)
                {
                    free.Push(newest);
                }
                newest = pending.Dequeue().Buffer;
            }
            if (newest == null)
            {
                return false;
            }
            new ReadOnlySpan<byte>(newest.BufferCore.Mapped, size).CopyTo(data);
            free.Push(newest);
            return true;
        }

        public void Dispose()
        {
            foreach (var (_, buffer) in pending)
            {
                buffer.Dispose();
            }
            pending.Clear();
            foreach (var buffer in free)
            {
                buffer.Dispose();
            }
            free.Clear();
        }
    }
}
