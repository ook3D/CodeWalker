using System;
using SharpDX.Direct3D;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// Textures at fixed places of the shader-visible heap, so that a shader can pick one by its number. All scenes on
    /// a device share them. The heap may be replaced by a larger one at any draw, and is then filled from the copy here.
    /// </summary>
    internal sealed class TextureSlots : IDisposable
    {
        public const int Capacity = 65536;

        private const D12.DescriptorHeapType Type = D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView;

        private readonly D12.ID3D12Device native;
        private readonly DescriptorRing ring;
        private readonly SlotAllocator slots;
        private readonly D12.ID3D12DescriptorHeap copies;
        private readonly nuint start;

        /// <summary>The number of an empty texture, which reads as zero.</summary>
        public const int None = 0;

        public int Used => slots.Used - 1;

        public TextureSlots(Device device, DescriptorRing ring)
        {
            native = device.Native;
            this.ring = ring;
            slots = new SlotAllocator(device, Capacity);
            copies = native.CreateDescriptorHeap(new D12.DescriptorHeapDescription(Type, Capacity, D12.DescriptorHeapFlags.None, 0));
            start = copies.GetCPUDescriptorHandleForHeapStart().Ptr;
            var empty = device.EmptyView((int)ShaderResourceViewDimension.Texture2D, false);
            for (var i = 0; i < Capacity; i++)
            {
                native.CopyDescriptorsSimple(1, GetCopy(i), empty, Type);
            }
            ring.Reserve(copies, Capacity);
            slots.Allocate(); // None
        }

        private D12.CpuDescriptorHandle GetCopy(int slot)
        {
            return new D12.CpuDescriptorHandle { Ptr = start + (nuint)slot * ring.Increment };
        }

        /// <returns>The number of the texture, or -1 if there is no room.</returns>
        public int Allocate(ShaderResourceView view)
        {
            var slot = slots.Allocate();
            if (slot >= 0)
            {
                native.CopyDescriptorsSimple(1, GetCopy(slot), view.ViewCore.Handle, Type);
                native.CopyDescriptorsSimple(1, ring.GetReserved(slot), view.ViewCore.Handle, Type);
            }
            return slot;
        }

        public void Free(int slot)
        {
            slots.Free(slot);
        }

        public void Dispose()
        {
            copies.Dispose();
        }
    }
}
