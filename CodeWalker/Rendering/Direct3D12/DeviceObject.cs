using System;
using System.Threading;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// What a public object stands for on the GPU. The GPU may still be reading it when the last user lets go,
    /// so the device destroys it once every submission that could have used it has finished.
    /// </summary>
    internal abstract class DeviceObject
    {
        public readonly Device Device;

        /// <summary>Context slots this is bound to. Only the thread using the context touches it.</summary>
        public int Bindings;

        /// <summary>Submission after which the GPU cannot use this any more, once it was released.</summary>
        public ulong ReleaseFence;

        private int references = 1;

        protected DeviceObject(Device device)
        {
            ArgumentNullException.ThrowIfNull(device);
            Device = device;
        }

        public void AddReference()
        {
            Interlocked.Increment(ref references);
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref references) == 0)
            {
                Device.Retire(this);
            }
        }

        public abstract void Destroy();
    }

    /// <summary>Base of everything created from a <see cref="Direct3D12.Device"/>.</summary>
    public abstract class DeviceChild : IDisposable
    {
        private int disposed;

        public Device Device { get; }
        public bool IsDisposed => Volatile.Read(ref disposed) != 0;
        public string? DebugName { get; set; }

        private protected DeviceChild(Device device)
        {
            ArgumentNullException.ThrowIfNull(device);
            Device = device;
        }

        /// <summary>Safe to call more than once, and while the GPU still uses the object.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                ReleaseCore();
            }
        }

        private protected virtual void ReleaseCore()
        {
        }
    }

    /// <summary>The adapter was reset, removed or its driver crashed. Everything created from the device is gone.</summary>
    public sealed class DeviceLostException(int reasonCode, string reason) : Exception("The graphics device was lost: " + reason)
    {
        public int ReasonCode { get; } = reasonCode;
        public string Reason { get; } = reason;
    }
}
