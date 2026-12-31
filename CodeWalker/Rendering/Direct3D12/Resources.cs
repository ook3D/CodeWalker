using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    internal abstract class ResourceCore(Device device) : DeviceObject(device)
    {
        /// <summary>The native resource, except for buffers that live inside a shared one.</summary>
        public D12.ID3D12Resource? Native;

        /// <summary>State of the whole resource, unless <see cref="SubresourceStates"/> is set.</summary>
        public D12.ResourceStates State;
        public D12.ResourceStates[]? SubresourceStates;
        public int SubresourceCount = 1;

        /// <summary>Written through an unordered view since the last barrier.</summary>
        public bool UnorderedWrites;

        /// <summary>The call that contains the latest transition of this resource.</summary>
        public long BarrierBatch = -1;

        public int ShaderBindings;
        public int OutputBindings;

        public override void Destroy()
        {
            Device.FreeLater(Native);
            Native = null;
        }
    }

    internal enum BufferKind
    {
        /// <summary>Kept in main memory and copied next to the draws that read it.</summary>
        Constant,
        /// <summary>In upload memory; every discard moves it to a new range.</summary>
        Dynamic,
        /// <summary>In video memory, filled once.</summary>
        Static,
        /// <summary>A resource of its own that compute shaders write.</summary>
        Unordered,
        Readback,
    }

    internal sealed unsafe class BufferCore : ResourceCore
    {
        public readonly BufferKind Kind;
        public readonly int Size;
        public readonly int Stride;

        /// <summary>Where the GPU finds the contents. For constant buffers only within one submission.</summary>
        public ulong Address;
        public BufferRange Range;

        /// <summary>How much of the buffer has memory. Less than its size after a discard that asked for less.</summary>
        public int Filled;

        /// <summary>Descriptors that have to follow when the contents move.</summary>
        private readonly List<ShaderResourceViewCore> views = [];

        // constant buffers
        public byte* Shadow;
        public bool Changed = true;
        public ulong UploadedIn;
        public int Covered;
        public int RequiredSize;
        /// <summary>If not zero, what the shaders read instead of the contents, see <see cref="DeviceContext.SetConstantsSource"/>.</summary>
        public ulong Source;
        public readonly uint[] BoundSlots = new uint[3];

        // readback buffers
        public byte* Mapped;
        public ulong WrittenIn;

        public BufferCore(Device device, in BufferDescription description, void* data) : base(device)
        {
            Size = description.SizeInBytes;
            Filled = Size;
            Stride = description.StructureByteStride;
            Kind = GetKind(description);
            var structured = (description.OptionFlags & ResourceOptionFlags.BufferStructured) != 0;
            switch (Kind)
            {
                case BufferKind.Constant:
                    RequiredSize = (Size + 255) & ~255;
                    Shadow = (byte*)NativeMemory.AlignedAlloc((nuint)RequiredSize, 32);
                    NativeMemory.Clear(Shadow, (nuint)RequiredSize);
                    if (data != null)
                    {
                        NativeMemory.Copy(data, Shadow, (nuint)Size);
                    }
                    break;
                case BufferKind.Dynamic:
                    Range = device.DynamicBuffers.Allocate(Size, Alignment);
                    Address = Range.Address;
                    if (data != null)
                    {
                        NativeMemory.Copy(data, Range.Block.Data + Range.Offset, (nuint)Size);
                    }
                    else
                    {
                        NativeMemory.Clear(Range.Block.Data + Range.Offset, (nuint)Size);
                    }
                    break;
                case BufferKind.Static:
                    Range = device.StaticBuffers.Allocate(Size, Alignment);
                    Address = Range.Address;
                    device.QueueUpload(this, data);
                    break;
                case BufferKind.Unordered:
                    if (!structured)
                    {
                        throw new NotSupportedException("Only structured buffers can have unordered access.");
                    }
                    // a new resource of its own is zeroed by the system
                    Native = device.CreateNativeBuffer(Size, D12.HeapType.Default, D12.ResourceFlags.AllowUnorderedAccess, D12.ResourceStates.Common, zeroed: true);
                    Address = Native.GPUVirtualAddress;
                    if (data != null)
                    {
                        device.QueueUpload(this, data);
                    }
                    break;
                case BufferKind.Readback:
                    Native = device.CreateNativeBuffer(Size, D12.HeapType.Readback, D12.ResourceFlags.None, D12.ResourceStates.CopyDest);
                    void* mapped = null;
                    Native.Map(0, &mapped).CheckError();
                    Mapped = (byte*)mapped;
                    break;
            }
            device.Track(this);
        }

        // A structured view addresses its first element by index, so the buffer has to start at a multiple of the stride.
        private long Alignment => Stride > 0 ? LeastCommonMultiple(Stride, 16) : 16;

        private static BufferKind GetKind(in BufferDescription description)
        {
            if (description.SizeInBytes <= 0)
            {
                throw new ArgumentException("A buffer needs a size above zero.");
            }
            if (description.Usage == ResourceUsage.Staging)
            {
                if ((description.CpuAccessFlags & CpuAccessFlags.Read) == 0)
                {
                    throw new NotSupportedException("Staging buffers are for reading back only.");
                }
                return BufferKind.Readback;
            }
            if ((description.BindFlags & BindFlags.ConstantBuffer) != 0)
            {
                if (description.BindFlags != BindFlags.ConstantBuffer)
                {
                    throw new ArgumentException("A constant buffer cannot be bound as anything else.");
                }
                if (description.SizeInBytes > 65536)
                {
                    throw new ArgumentException($"A constant buffer holds at most 65536 bytes, not {description.SizeInBytes}.");
                }
                return BufferKind.Constant;
            }
            if ((description.BindFlags & BindFlags.UnorderedAccess) != 0)
            {
                return BufferKind.Unordered;
            }
            return description.Usage == ResourceUsage.Dynamic ? BufferKind.Dynamic : BufferKind.Static;
        }

        private static long LeastCommonMultiple(long a, long b)
        {
            long x = a, y = b;
            while (y != 0)
            {
                (x, y) = (y, x % y);
            }
            return a / x * b;
        }

        /// <summary>The resource and offset that copies use. Not for constant buffers.</summary>
        public D12.ID3D12Resource CopySource(out long offset)
        {
            offset = Native != null ? 0 : Range.Offset;
            return Native ?? Range.Block.Resource;
        }

        /// <summary>Moves the contents to new memory. Draws recorded so far keep reading the old range.</summary>
        public void Rename(int size)
        {
            var heap = Kind == BufferKind.Dynamic ? Device.DynamicBuffers : Device.StaticBuffers;
            var old = Range;
            Range = heap.Allocate(size, Alignment);
            Address = Range.Address;
            Filled = size;
            Device.RetireRange(heap, old);
            lock (views)
            {
                foreach (var view in views)
                {
                    view.CreateDescriptor();
                }
            }
        }

        public void AddView(ShaderResourceViewCore view)
        {
            lock (views)
            {
                views.Add(view);
            }
        }

        public void RemoveView(ShaderResourceViewCore view)
        {
            lock (views)
            {
                views.Remove(view);
            }
        }

        public override void Destroy()
        {
            if (Shadow != null)
            {
                NativeMemory.AlignedFree(Shadow);
                Shadow = null;
            }
            if (Range.Block != null)
            {
                (Kind == BufferKind.Dynamic ? Device.DynamicBuffers : Device.StaticBuffers).Free(Range);
                Range = default;
            }
            Mapped = null;
            base.Destroy();
        }
    }

    internal sealed unsafe class TextureCore : ResourceCore
    {
        public readonly Texture2DDescription Description;
        public readonly int PlaneCount;

        // readback textures are buffers laid out like the texture
        public byte* Mapped;
        public ulong WrittenIn;
        public readonly D12.PlacedSubresourceFootPrint[]? Footprints;
        public readonly uint[]? RowCounts;

        public bool IsReadback => Footprints != null;

        public TextureCore(Device device, Texture2DDescription description, ReadOnlySpan<DataBox> data) : base(device)
        {
            if (description.Width <= 0 || description.Height <= 0 || description.ArraySize <= 0 || description.MipLevels < 0)
            {
                throw new ArgumentException($"A texture cannot be {description.Width} x {description.Height} with {description.ArraySize} slices and {description.MipLevels} mips.");
            }
            if (description.MipLevels == 0)
            {
                description.MipLevels = 1 + (int)Math.Log2(Math.Max(description.Width, description.Height));
            }
            description.SampleDescription.Count = Math.Max(1, description.SampleDescription.Count);
            Description = description;
            PlaneCount = Formats.PlaneCount(description.Format);
            var subresources = description.MipLevels * description.ArraySize;
            if (!data.IsEmpty && data.Length < subresources)
            {
                throw new ArgumentException($"Initial data covers {data.Length} of the {subresources} subresources.");
            }

            var flags = D12.ResourceFlags.None;
            if ((description.BindFlags & BindFlags.RenderTarget) != 0)
            {
                flags |= D12.ResourceFlags.AllowRenderTarget;
            }
            if ((description.BindFlags & BindFlags.DepthStencil) != 0)
            {
                flags |= D12.ResourceFlags.AllowDepthStencil;
                if ((description.BindFlags & BindFlags.ShaderResource) == 0)
                {
                    flags |= D12.ResourceFlags.DenyShaderResource;
                }
            }
            if ((description.BindFlags & BindFlags.UnorderedAccess) != 0)
            {
                flags |= D12.ResourceFlags.AllowUnorderedAccess;
            }
            var native = new D12.ResourceDescription(D12.ResourceDimension.Texture2D, 0, (ulong)description.Width, (uint)description.Height,
                (ushort)description.ArraySize, (ushort)description.MipLevels, Formats.Native(description.Format),
                (uint)description.SampleDescription.Count, (uint)description.SampleDescription.Quality, D12.TextureLayout.Unknown, flags);

            if (description.Usage == ResourceUsage.Staging)
            {
                if ((description.CpuAccessFlags & CpuAccessFlags.Read) == 0 || PlaneCount > 1)
                {
                    throw new NotSupportedException("Staging textures are for reading back single-plane formats only.");
                }
                Footprints = new D12.PlacedSubresourceFootPrint[subresources];
                RowCounts = new uint[subresources];
                device.Native.GetCopyableFootprints(native, 0, (uint)subresources, 0, Footprints, RowCounts, new ulong[subresources], out var total);
                Native = device.CreateNativeBuffer((long)total, D12.HeapType.Readback, D12.ResourceFlags.None, D12.ResourceStates.CopyDest);
                void* mapped = null;
                Native.Map(0, &mapped).CheckError();
                Mapped = (byte*)mapped;
                device.Track(this);
                return;
            }

            D12.ClearValue? clear = null;
            if ((flags & D12.ResourceFlags.AllowDepthStencil) != 0)
            {
                clear = new D12.ClearValue(Formats.Native(Formats.ToDepth(description.Format)), description.OptimizedClearDepth, 0);
            }
            else if ((flags & D12.ResourceFlags.AllowRenderTarget) != 0 && !Formats.IsTypeless(Formats.ToColour(description.Format)))
            {
                clear = new D12.ClearValue(Formats.Native(Formats.ToColour(description.Format)), new Vortice.Mathematics.Color4(0, 0, 0, 0));
            }

            SubresourceCount = subresources * PlaneCount;
            var target = (flags & (D12.ResourceFlags.AllowRenderTarget | D12.ResourceFlags.AllowDepthStencil)) != 0;
            // Textures without data start zeroed, so a missing clear looks the same every time. The rest is overwritten anyway.
            Native = device.CreateNativeTexture(native, D12.ResourceStates.Common, clear, zeroed: target || data.IsEmpty);
            if (data.IsEmpty)
            {
                State = D12.ResourceStates.Common;
            }
            else
            {
                // The upload is executed ahead of the command list that first uses the texture, and leaves it in this state.
                State = StateTracker.ShaderRead;
                device.QueueUpload(this, native, data);
            }
            device.Track(this);
        }

        public override void Destroy()
        {
            Mapped = null;
            base.Destroy();
        }
    }

    public abstract class Resource : DeviceChild
    {
        internal ResourceCore Core { get; }

        private protected Resource(Device device, ResourceCore core) : base(device)
        {
            Core = core;
        }

        /// <summary>The ID3D12Resource, or zero for a buffer that shares one with others.</summary>
        public IntPtr NativePointer => IsDisposed ? IntPtr.Zero : Core.Native?.NativePointer ?? IntPtr.Zero;

        private protected override void ReleaseCore()
        {
            Core.Release();
        }
    }

    public sealed unsafe class Buffer : Resource
    {
        public BufferDescription Description { get; }

        internal BufferCore BufferCore => (BufferCore)Core;

        public Buffer(Device device, BufferDescription description) : this(device, description, new BufferCore(device, description, null))
        {
        }

        public Buffer(Device device, int sizeInBytes, ResourceUsage usage, BindFlags bindFlags, CpuAccessFlags accessFlags, ResourceOptionFlags optionFlags, int structureByteStride)
            : this(device, new BufferDescription(sizeInBytes, usage, bindFlags, accessFlags, optionFlags, structureByteStride))
        {
        }

        private Buffer(Device device, in BufferDescription description, BufferCore core) : base(device, core)
        {
            Description = description;
        }

        public static Buffer Create<T>(Device device, BindFlags bindFlags, T[] data, int sizeInBytes = 0, ResourceUsage usage = ResourceUsage.Default,
            CpuAccessFlags accessFlags = CpuAccessFlags.None, ResourceOptionFlags optionFlags = ResourceOptionFlags.None, int structureByteStride = 0) where T : struct
        {
            ArgumentNullException.ThrowIfNull(data);
            var available = (long)data.Length * Unsafe.SizeOf<T>();
            var description = new BufferDescription(sizeInBytes > 0 ? sizeInBytes : checked((int)available), usage, bindFlags, accessFlags, optionFlags, structureByteStride);
            if (description.SizeInBytes > available)
            {
                throw new ArgumentException($"The buffer needs {description.SizeInBytes} bytes of initial data but was given {available}.");
            }
            if (available == 0)
            {
                throw new ArgumentException("A buffer cannot be created from an empty array.");
            }
            fixed (byte* source = &Unsafe.As<T, byte>(ref data[0]))
            {
                return new Buffer(device, description, new BufferCore(device, description, source));
            }
        }
    }

    public sealed class Texture2D : Resource
    {
        /// <summary>With the mip count filled in when a full chain was asked for.</summary>
        public Texture2DDescription Description => TextureCore.Description;

        internal TextureCore TextureCore => (TextureCore)Core;

        public Texture2D(Device device, Texture2DDescription description) : this(device, new TextureCore(device, description, default))
        {
        }

        public Texture2D(Device device, Texture2DDescription description, params DataBox[] data) : this(device, new TextureCore(device, description, data))
        {
        }

        public Texture2D(Device device, Texture2DDescription description, params DataRectangle[] data) : this(device, new TextureCore(device, description, ToBoxes(data)))
        {
        }

        internal Texture2D(Device device, TextureCore core) : base(device, core)
        {
        }

        private static DataBox[] ToBoxes(DataRectangle[] data)
        {
            return Array.ConvertAll(data, rectangle => new DataBox(rectangle.DataPointer, rectangle.Pitch, 0));
        }
    }
}
