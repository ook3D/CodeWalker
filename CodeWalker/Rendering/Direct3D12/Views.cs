using System;
using SharpDX.Direct3D;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    internal abstract class ViewCore : DeviceObject
    {
        public readonly ResourceCore Resource;
        public D12.CpuDescriptorHandle Handle;

        /// <summary>The part of a texture that is seen through the view.</summary>
        public SubresourceRange Range;

        protected ViewCore(Device device, ResourceCore resource) : base(device)
        {
            Resource = resource;
        }

        protected abstract DescriptorPool Pool { get; }

        /// <summary>Last step of every constructor: one that throws before it holds on to nothing.</summary>
        protected void Complete()
        {
            Resource.AddReference();
            Device.Track(this);
        }

        public override void Destroy()
        {
            Pool.Free(Handle);
            Resource.Release();
        }

        protected static TextureCore RequireTexture(ResourceCore resource, BindFlags flag, string view)
        {
            if (resource is not TextureCore texture || (texture.Description.BindFlags & flag) == 0)
            {
                throw new ArgumentException($"The resource was not created for use as a {view}.");
            }
            return texture;
        }

        protected static Format RequireFormat(Format requested, Format resource)
        {
            var format = requested == Format.Unknown ? resource : requested;
            if (Formats.IsTypeless(format))
            {
                throw new ArgumentException($"A view of a {resource} texture has to name the format to use.");
            }
            return format;
        }

        /// <param name="count">-1 or 0 stands for everything after the first one, as in Direct3D 11.</param>
        protected static int Resolve(int first, int count, int available, string what)
        {
            var resolved = count <= 0 ? available - first : count;
            if (first < 0 || resolved <= 0 || first + resolved > available)
            {
                throw new ArgumentException($"The view asks for {what} {first} to {first + resolved - 1} of {available}.");
            }
            return resolved;
        }
    }

    internal sealed class ShaderResourceViewCore : ViewCore
    {
        private const uint DefaultComponentMapping = 5768; // red, green, blue and alpha as they are

        private readonly ShaderResourceViewDescription description;

        /// <summary>Changes whenever the descriptor does, so that a table made from an old one is noticed.</summary>
        public ulong ContentId;

        /// <summary>Compared with what the shader declares. Texture arrays, cubes and so on are not interchangeable.</summary>
        public readonly int Dimension;

        protected override DescriptorPool Pool => Device.ShaderViews;

        public ShaderResourceViewCore(Device device, ResourceCore resource, ref ShaderResourceViewDescription view) : base(device, resource)
        {
            if (resource is TextureCore)
            {
                var texture = RequireTexture(resource, BindFlags.ShaderResource, "shader resource");
                var target = texture.Description;
                var multisampled = target.SampleDescription.Count > 1;
                if (view.Dimension == ShaderResourceViewDimension.Unknown)
                {
                    view.Dimension = multisampled ? ShaderResourceViewDimension.Texture2DMultisampled
                        : (target.OptionFlags & ResourceOptionFlags.TextureCube) != 0 ? ShaderResourceViewDimension.TextureCube
                        : target.ArraySize > 1 ? ShaderResourceViewDimension.Texture2DArray : ShaderResourceViewDimension.Texture2D;
                }
                view.Format = RequireFormat(view.Format, target.Format);
                if (Formats.IsDepthStencil(view.Format))
                {
                    throw new ArgumentException($"A shader cannot read {view.Format}. Use the colour format of the same size.");
                }
                var plane = Formats.StencilPlane(view.Format);
                switch (view.Dimension)
                {
                    case ShaderResourceViewDimension.Texture2D:
                        view.Texture2D.MipLevels = Resolve(view.Texture2D.MostDetailedMip, view.Texture2D.MipLevels, target.MipLevels, "mips");
                        Range = new SubresourceRange(view.Texture2D.MostDetailedMip, view.Texture2D.MipLevels, 0, 1, plane, 1);
                        break;
                    case ShaderResourceViewDimension.Texture2DArray:
                        view.Texture2DArray.MipLevels = Resolve(view.Texture2DArray.MostDetailedMip, view.Texture2DArray.MipLevels, target.MipLevels, "mips");
                        view.Texture2DArray.ArraySize = Resolve(view.Texture2DArray.FirstArraySlice, view.Texture2DArray.ArraySize, target.ArraySize, "slices");
                        Range = new SubresourceRange(view.Texture2DArray.MostDetailedMip, view.Texture2DArray.MipLevels,
                            view.Texture2DArray.FirstArraySlice, view.Texture2DArray.ArraySize, plane, 1);
                        break;
                    case ShaderResourceViewDimension.TextureCube:
                        if (target.ArraySize < 6)
                        {
                            throw new ArgumentException("A cube view needs six slices.");
                        }
                        view.TextureCube.MipLevels = Resolve(view.TextureCube.MostDetailedMip, view.TextureCube.MipLevels, target.MipLevels, "mips");
                        Range = new SubresourceRange(view.TextureCube.MostDetailedMip, view.TextureCube.MipLevels, 0, 6, plane, 1);
                        break;
                    case ShaderResourceViewDimension.Texture2DMultisampled:
                        Range = new SubresourceRange(0, 1, 0, 1, plane, 1);
                        break;
                    default:
                        throw new NotSupportedException($"{view.Dimension} shader resource views are not supported.");
                }
                if (multisampled != (view.Dimension == ShaderResourceViewDimension.Texture2DMultisampled))
                {
                    throw new ArgumentException($"A {view.Dimension} view does not fit a texture with {target.SampleDescription.Count} samples.");
                }
            }
            else
            {
                var buffer = (BufferCore)resource;
                if (buffer.Kind is BufferKind.Constant or BufferKind.Readback || buffer.Stride <= 0)
                {
                    throw new ArgumentException("Only structured buffers can be shader resources.");
                }
                view.Dimension = ShaderResourceViewDimension.Buffer;
                view.Buffer.ElementCount = Resolve(view.Buffer.FirstElement, view.Buffer.ElementCount, buffer.Size / buffer.Stride, "elements");
            }
            Dimension = (int)view.Dimension;
            description = view;
            Handle = Pool.Allocate();
            CreateDescriptor();
            (resource as BufferCore)?.AddView(this);
            Complete();
        }

        public void CreateDescriptor()
        {
            var native = new D12.ShaderResourceViewDescription
            {
                Format = Formats.Native(description.Format),
                ViewDimension = (D12.ShaderResourceViewDimension)description.Dimension,
                Shader4ComponentMapping = DefaultComponentMapping,
            };
            var resource = Resource.Native;
            var plane = (uint)Formats.StencilPlane(description.Format);
            switch (description.Dimension)
            {
                case ShaderResourceViewDimension.Buffer:
                    var buffer = (BufferCore)Resource;
                    resource = buffer.CopySource(out var offset);
                    native.Format = Vortice.DXGI.Format.Unknown;
                    native.Buffer.FirstElement = (ulong)(offset / buffer.Stride + description.Buffer.FirstElement);
                    native.Buffer.NumElements = (uint)Math.Clamp(buffer.Filled / buffer.Stride - description.Buffer.FirstElement, 1, description.Buffer.ElementCount);
                    native.Buffer.StructureByteStride = (uint)buffer.Stride;
                    break;
                case ShaderResourceViewDimension.Texture2D:
                    native.Texture2D.MostDetailedMip = (uint)description.Texture2D.MostDetailedMip;
                    native.Texture2D.MipLevels = (uint)description.Texture2D.MipLevels;
                    native.Texture2D.PlaneSlice = plane;
                    break;
                case ShaderResourceViewDimension.Texture2DArray:
                    native.Texture2DArray.MostDetailedMip = (uint)description.Texture2DArray.MostDetailedMip;
                    native.Texture2DArray.MipLevels = (uint)description.Texture2DArray.MipLevels;
                    native.Texture2DArray.FirstArraySlice = (uint)description.Texture2DArray.FirstArraySlice;
                    native.Texture2DArray.ArraySize = (uint)description.Texture2DArray.ArraySize;
                    native.Texture2DArray.PlaneSlice = plane;
                    break;
                case ShaderResourceViewDimension.TextureCube:
                    native.TextureCube.MostDetailedMip = (uint)description.TextureCube.MostDetailedMip;
                    native.TextureCube.MipLevels = (uint)description.TextureCube.MipLevels;
                    break;
            }
            Device.Native.CreateShaderResourceView(resource, native, Handle);
            ContentId = Device.NextDescriptorId();
        }

        public override void Destroy()
        {
            (Resource as BufferCore)?.RemoveView(this);
            base.Destroy();
        }
    }

    internal sealed class RenderTargetViewCore : ViewCore
    {
        public readonly RenderTargetViewDescription Description;
        public readonly SampleDescription Samples;

        protected override DescriptorPool Pool => Device.TargetViews;

        public RenderTargetViewCore(Device device, ResourceCore resource, RenderTargetViewDescription view) : base(device, resource)
        {
            var target = RequireTexture(resource, BindFlags.RenderTarget, "render target").Description;
            Samples = target.SampleDescription;
            if (view.Dimension == RenderTargetViewDimension.Unknown)
            {
                view.Dimension = Samples.Count > 1 ? RenderTargetViewDimension.Texture2DMultisampled
                    : target.ArraySize > 1 ? RenderTargetViewDimension.Texture2DArray : RenderTargetViewDimension.Texture2D;
            }
            view.Format = RequireFormat(view.Format, target.Format);
            var native = new D12.RenderTargetViewDescription { Format = Formats.Native(view.Format), ViewDimension = (D12.RenderTargetViewDimension)view.Dimension };
            switch (view.Dimension)
            {
                case RenderTargetViewDimension.Texture2D:
                    Resolve(view.Texture2D.MipSlice, 1, target.MipLevels, "mips");
                    native.Texture2D.MipSlice = (uint)view.Texture2D.MipSlice;
                    Range = new SubresourceRange(view.Texture2D.MipSlice, 1, 0, 1, 0, 1);
                    break;
                case RenderTargetViewDimension.Texture2DArray:
                    Resolve(view.Texture2DArray.MipSlice, 1, target.MipLevels, "mips");
                    view.Texture2DArray.ArraySize = Resolve(view.Texture2DArray.FirstArraySlice, view.Texture2DArray.ArraySize, target.ArraySize, "slices");
                    native.Texture2DArray.MipSlice = (uint)view.Texture2DArray.MipSlice;
                    native.Texture2DArray.FirstArraySlice = (uint)view.Texture2DArray.FirstArraySlice;
                    native.Texture2DArray.ArraySize = (uint)view.Texture2DArray.ArraySize;
                    Range = new SubresourceRange(view.Texture2DArray.MipSlice, 1, view.Texture2DArray.FirstArraySlice, view.Texture2DArray.ArraySize, 0, 1);
                    break;
                case RenderTargetViewDimension.Texture2DMultisampled:
                    Range = new SubresourceRange(0, 1, 0, 1, 0, 1);
                    break;
                default:
                    throw new NotSupportedException($"{view.Dimension} render target views are not supported.");
            }
            if (Samples.Count > 1 != (view.Dimension == RenderTargetViewDimension.Texture2DMultisampled))
            {
                throw new ArgumentException($"A {view.Dimension} view does not fit a texture with {Samples.Count} samples.");
            }
            Description = view;
            Handle = Pool.Allocate();
            device.Native.CreateRenderTargetView(resource.Native, native, Handle);
            Complete();
        }
    }

    internal sealed class DepthStencilViewCore : ViewCore
    {
        public readonly DepthStencilViewDescription Description;
        public readonly SampleDescription Samples;
        public readonly SubresourceRange DepthRange;
        public readonly SubresourceRange StencilRange;
        public readonly bool HasStencil;

        public bool ReadOnlyDepth => (Description.Flags & DepthStencilViewFlags.ReadOnlyDepth) != 0;
        public bool ReadOnlyStencil => (Description.Flags & DepthStencilViewFlags.ReadOnlyStencil) != 0;

        protected override DescriptorPool Pool => Device.DepthViews;

        public DepthStencilViewCore(Device device, ResourceCore resource, DepthStencilViewDescription view) : base(device, resource)
        {
            var target = RequireTexture(resource, BindFlags.DepthStencil, "depth buffer").Description;
            Samples = target.SampleDescription;
            if (view.Dimension == DepthStencilViewDimension.Unknown)
            {
                view.Dimension = Samples.Count > 1 ? DepthStencilViewDimension.Texture2DMultisampled
                    : target.ArraySize > 1 ? DepthStencilViewDimension.Texture2DArray : DepthStencilViewDimension.Texture2D;
            }
            view.Format = RequireFormat(view.Format, target.Format);
            if (!Formats.IsDepthStencil(view.Format))
            {
                throw new ArgumentException($"{view.Format} is not a depth format.");
            }
            HasStencil = Formats.HasStencil(view.Format);
            if (!HasStencil)
            {
                view.Flags &= ~DepthStencilViewFlags.ReadOnlyStencil;
            }
            var native = new D12.DepthStencilViewDescription
            {
                Format = Formats.Native(view.Format),
                ViewDimension = (D12.DepthStencilViewDimension)view.Dimension,
                Flags = (D12.DepthStencilViewFlags)view.Flags,
            };
            var mip = 0;
            var slice = 0;
            var slices = 1;
            switch (view.Dimension)
            {
                case DepthStencilViewDimension.Texture2D:
                    mip = view.Texture2D.MipSlice;
                    native.Texture2D.MipSlice = (uint)mip;
                    break;
                case DepthStencilViewDimension.Texture2DArray:
                    mip = view.Texture2DArray.MipSlice;
                    slice = view.Texture2DArray.FirstArraySlice;
                    slices = view.Texture2DArray.ArraySize = Resolve(slice, view.Texture2DArray.ArraySize, target.ArraySize, "slices");
                    native.Texture2DArray.MipSlice = (uint)mip;
                    native.Texture2DArray.FirstArraySlice = (uint)slice;
                    native.Texture2DArray.ArraySize = (uint)slices;
                    break;
                case DepthStencilViewDimension.Texture2DMultisampled:
                    break;
                default:
                    throw new NotSupportedException($"{view.Dimension} depth views are not supported.");
            }
            Resolve(mip, 1, target.MipLevels, "mips");
            if (Samples.Count > 1 != (view.Dimension == DepthStencilViewDimension.Texture2DMultisampled))
            {
                throw new ArgumentException($"A {view.Dimension} view does not fit a texture with {Samples.Count} samples.");
            }
            Range = new SubresourceRange(mip, 1, slice, slices, 0, HasStencil ? 2 : 1);
            DepthRange = new SubresourceRange(mip, 1, slice, slices, 0, 1);
            StencilRange = new SubresourceRange(mip, 1, slice, slices, 1, 1);
            Description = view;
            Handle = Pool.Allocate();
            device.Native.CreateDepthStencilView(resource.Native, native, Handle);
            Complete();
        }

        /// <summary>True when binding this for output would write to what the shader view reads.</summary>
        public bool Writes(in SubresourceRange range)
        {
            return (!ReadOnlyDepth && DepthRange.Overlaps(range)) || (HasStencil && !ReadOnlyStencil && StencilRange.Overlaps(range));
        }
    }

    internal sealed class UnorderedAccessViewCore : ViewCore
    {
        public readonly UnorderedAccessViewDescription Description;

        protected override DescriptorPool Pool => Device.ShaderViews;

        public UnorderedAccessViewCore(Device device, ResourceCore resource, UnorderedAccessViewDescription view) : base(device, resource)
        {
            var native = new D12.UnorderedAccessViewDescription();
            if (resource is BufferCore buffer)
            {
                if (buffer.Kind != BufferKind.Unordered)
                {
                    throw new ArgumentException("The buffer was not created for unordered access.");
                }
                view.Dimension = UnorderedAccessViewDimension.Buffer;
                view.Buffer.ElementCount = Resolve(view.Buffer.FirstElement, view.Buffer.ElementCount, buffer.Size / buffer.Stride, "elements");
                native.ViewDimension = D12.UnorderedAccessViewDimension.Buffer;
                native.Buffer.FirstElement = (ulong)view.Buffer.FirstElement;
                native.Buffer.NumElements = (uint)view.Buffer.ElementCount;
                native.Buffer.StructureByteStride = (uint)buffer.Stride;
            }
            else
            {
                var target = RequireTexture(resource, BindFlags.UnorderedAccess, "unordered access target").Description;
                if (view.Dimension is not (UnorderedAccessViewDimension.Unknown or UnorderedAccessViewDimension.Texture2D))
                {
                    throw new NotSupportedException($"{view.Dimension} unordered access views are not supported.");
                }
                view.Dimension = UnorderedAccessViewDimension.Texture2D;
                view.Format = RequireFormat(view.Format, target.Format);
                Resolve(view.Texture2D.MipSlice, 1, target.MipLevels, "mips");
                native.ViewDimension = D12.UnorderedAccessViewDimension.Texture2D;
                native.Format = Formats.Native(view.Format);
                native.Texture2D.MipSlice = (uint)view.Texture2D.MipSlice;
                Range = new SubresourceRange(view.Texture2D.MipSlice, 1, 0, 1, 0, 1);
            }
            Description = view;
            Handle = Pool.Allocate();
            device.Native.CreateUnorderedAccessView(resource.Native, null, native, Handle);
            Complete();
        }
    }

    public abstract class ResourceView : DeviceChild
    {
        internal ViewCore Core { get; }

        private protected ResourceView(Device device, ViewCore core) : base(device)
        {
            Core = core;
        }

        private protected override void ReleaseCore()
        {
            Core.Release();
        }

        private protected static ResourceCore CoreOf(Resource resource)
        {
            ArgumentNullException.ThrowIfNull(resource);
            ObjectDisposedException.ThrowIf(resource.IsDisposed, resource);
            return resource.Core;
        }
    }

    public sealed class ShaderResourceView : ResourceView
    {
        public ShaderResourceViewDescription Description { get; }

        internal ShaderResourceViewCore ViewCore => (ShaderResourceViewCore)Core;

        public ShaderResourceView(Device device, Resource resource) : this(device, resource, default)
        {
        }

        public ShaderResourceView(Device device, Resource resource, ShaderResourceViewDescription description)
            : base(device, new ShaderResourceViewCore(device, CoreOf(resource), ref description))
        {
            Description = description;
        }
    }

    public sealed class RenderTargetView : ResourceView
    {
        public RenderTargetViewDescription Description => ViewCore.Description;

        internal RenderTargetViewCore ViewCore => (RenderTargetViewCore)Core;

        public RenderTargetView(Device device, Resource resource) : this(device, resource, default)
        {
        }

        public RenderTargetView(Device device, Resource resource, RenderTargetViewDescription description)
            : base(device, new RenderTargetViewCore(device, CoreOf(resource), description))
        {
        }

        internal RenderTargetView(RenderTargetViewCore core) : base(core.Device, core)
        {
        }
    }

    public sealed class DepthStencilView : ResourceView
    {
        public DepthStencilViewDescription Description => ViewCore.Description;

        internal DepthStencilViewCore ViewCore => (DepthStencilViewCore)Core;

        public DepthStencilView(Device device, Resource resource) : this(device, resource, default)
        {
        }

        public DepthStencilView(Device device, Resource resource, DepthStencilViewDescription description)
            : base(device, new DepthStencilViewCore(device, CoreOf(resource), description))
        {
        }

        internal DepthStencilView(DepthStencilViewCore core) : base(core.Device, core)
        {
        }
    }

    public sealed class UnorderedAccessView : ResourceView
    {
        public UnorderedAccessViewDescription Description => ViewCore.Description;

        internal UnorderedAccessViewCore ViewCore => (UnorderedAccessViewCore)Core;

        public UnorderedAccessView(Device device, Resource resource) : this(device, resource, default)
        {
        }

        public UnorderedAccessView(Device device, Resource resource, UnorderedAccessViewDescription description)
            : base(device, new UnorderedAccessViewCore(device, CoreOf(resource), description))
        {
        }
    }
}
