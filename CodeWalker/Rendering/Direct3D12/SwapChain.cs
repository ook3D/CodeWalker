using System;
using Vortice.DXGI;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// The window's picture. Drawing goes to a texture of the requested format and sample count, because flip-model
    /// swap chains take neither samples nor sRGB; presenting resolves or copies it into the buffer that is shown.
    /// </summary>
    public sealed class SwapChain : DeviceChild
    {
        private const int BufferCount = 3;

        private readonly IDXGISwapChain3 native;
        private readonly SampleDescription samples;
        private readonly SwapChainFlags flags;
        private readonly bool canTear;
        private readonly D12.ID3D12Resource?[] buffers = new D12.ID3D12Resource?[BufferCount];
        private Texture2D? target;

        public Format Format { get; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// <summary>The IDXGISwapChain3.</summary>
        public IntPtr NativePointer => IsDisposed ? IntPtr.Zero : native.NativePointer;

        /// <param name="format">A typed format, for example R8G8B8A8_UNorm. Views of the back buffer may use its sRGB twin.</param>
        public SwapChain(Device device, IntPtr window, int width, int height, Format format, SampleDescription samples) : base(device)
        {
            Format = format;
            this.samples = samples;
            Width = Math.Max(1, width);
            Height = Math.Max(1, height);
            using (var factory = device.Factory.QueryInterfaceOrNull<IDXGIFactory5>())
            {
                // Without this, presenting without vertical sync is still held back to the refresh rate.
                canTear = factory != null && (bool)factory.PresentAllowTearing;
            }
            flags = canTear ? SwapChainFlags.AllowTearing : SwapChainFlags.None;
            var description = new SwapChainDescription1((uint)Width, (uint)Height, Formats.Native(format), false, Usage.RenderTargetOutput, BufferCount,
                Scaling.Stretch, SwapEffect.FlipDiscard, AlphaMode.Ignore, flags)
            {
                SampleDescription = new Vortice.DXGI.SampleDescription(1, 0),
            };
            using (var created = device.Factory.CreateSwapChainForHwnd(device.Queue, window, description))
            {
                native = created.QueryInterface<IDXGISwapChain3>();
            }
            device.Factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAll);
            CreateTarget();
        }

        private void CreateTarget()
        {
            for (uint i = 0; i < BufferCount; i++)
            {
                buffers[i] = native.GetBuffer<D12.ID3D12Resource>(i);
            }
            target = new Texture2D(Device, new Texture2DDescription
            {
                Width = Width,
                Height = Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format switch
                {
                    Format.R8G8B8A8_UNorm => Format.R8G8B8A8_Typeless,
                    Format.B8G8R8A8_UNorm => Format.B8G8R8A8_Typeless,
                    _ => Format,
                },
                SampleDescription = samples,
                BindFlags = BindFlags.RenderTarget,
            })
            { DebugName = "back buffer" };
        }

        private void ReleaseBuffers()
        {
            target?.Dispose();
            target = null;
            for (var i = 0; i < buffers.Length; i++)
            {
                buffers[i]?.Dispose();
                buffers[i] = null;
            }
        }

        /// <summary>
        /// The texture to draw to, as a reference of the caller's own to dispose. It is the same texture every frame until
        /// the size changes. Views of it have to name a format, because it has none.
        /// </summary>
        public Texture2D GetBackBuffer()
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            target!.TextureCore.AddReference();
            return new Texture2D(Device, target.TextureCore);
        }

        /// <summary>Views of the old back buffer have to be made again afterwards. A minimised window counts as one pixel.</summary>
        public void ResizeBuffers(int width, int height)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            Idle();
            ReleaseBuffers();
            var result = native.ResizeBuffers(BufferCount, (uint)width, (uint)height, Vortice.DXGI.Format.Unknown, flags);
            if (result.Failure)
            {
                Device.ThrowIfRemoved(result);
                result.CheckError();
            }
            Width = width;
            Height = height;
            CreateTarget();
        }

        // DXGI refuses to resize or free buffers that commands still refer to.
        private void Idle()
        {
            if (Device.Lost == null)
            {
                Device.WaitFor(Device.ImmediateContext.Submit());
            }
        }

        /// <summary>
        /// Shows the frame, then waits until no more than two are in flight. Throws <see cref="DeviceLostException"/> when
        /// the adapter was reset or removed.
        /// </summary>
        /// <param name="syncInterval">0 presents at once, 1 waits for the next refresh.</param>
        public void Present(int syncInterval)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            var context = Device.ImmediateContext;
            context.CopyToBackBuffer(target!.TextureCore, buffers[native.CurrentBackBufferIndex]!, Format);
            context.Submit();
            var result = native.Present((uint)syncInterval, syncInterval == 0 && canTear ? PresentFlags.AllowTearing : PresentFlags.None);
            if (result.Failure)
            {
                Device.ThrowIfRemoved(result);
                result.CheckError();
            }
            Device.EndFrame();
        }

        private protected override void ReleaseCore()
        {
            if (!Device.IsDisposed)
            {
                try
                {
                    Idle();
                }
                catch (DeviceLostException)
                {
                    // nothing refers to the buffers any more
                }
            }
            ReleaseBuffers();
            native.Dispose();
        }
    }
}
