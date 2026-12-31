using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using SharpDX.Direct3D;
using SharpGen.Runtime;
using Vortice.DXGI;
using D12 = Vortice.Direct3D12;
using DataBox = SharpDX.DataBox;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// A Direct3D 12 device that behaves like the Direct3D 11 one the renderer was written for. Resources, views,
    /// states and shaders may be created and disposed on any thread; the context belongs to one thread at a time.
    /// </summary>
    public sealed class Device : IDisposable
    {
        private const int FramesInFlight = 2;
        private const int MaximumOpenSubmissions = 16;

        private static readonly Lock debugLock = new();
        private static readonly Lock softwareLock = new();
        private static bool debugEnabled;
        private static bool createdWithoutDebug;

        internal readonly D12.ID3D12Device Native;
        internal readonly IDXGIFactory4 Factory;
        internal readonly D12.ID3D12CommandQueue Queue;
        internal readonly DescriptorPool ShaderViews;
        internal readonly DescriptorPool TargetViews;
        internal readonly DescriptorPool DepthViews;
        internal readonly BufferHeap StaticBuffers;
        internal readonly BufferHeap DynamicBuffers;
        internal readonly StagingMemory Staging;
        internal readonly Interned<ShaderCore> Shaders = new();
        internal readonly Interned<InputLayoutCore> InputLayouts = new();
        internal readonly Interned<BlendCore> BlendStates = new();
        internal readonly Interned<RasterizerCore> RasterizerStates = new();
        internal readonly Interned<DepthStencilCore> DepthStencilStates = new();
        internal readonly Interned<SamplerCore> Samplers = new();
        internal readonly SamplerCore DefaultSampler;
        internal readonly PipelineCache Pipelines;
        internal readonly D12.ID3D12RootSignature GraphicsRoot;
        internal readonly D12.ID3D12RootSignature ComputeRoot;

        /// <summary>Tier 1 hardware wants every slot of a table filled, also the ones no shader reads.</summary>
        internal readonly bool FillsWholeTables;

        /// <summary>Settable, so that tests can stand in for old hardware.</summary>
        internal D12.ResourceBindingTier BindingTier { get; set; }

        /// <summary>Made on first use: only the world view needs it.</summary>
        internal IndirectCommands Indirect => indirect.Value;

        private readonly IDXGIAdapter1 adapter;
        private readonly IDXGIAdapter3? memoryAdapter;
        private readonly D12.ID3D12Fence fence;
        private readonly AutoResetEvent fenceEvent = new(false);
        private readonly Dictionary<(int Dimension, bool Structured), D12.CpuDescriptorHandle> emptyViews = [];
        private readonly D12.CpuDescriptorHandle emptyUnordered;
        private readonly D12.CpuDescriptorHandle emptyTarget;
        private readonly D12.CpuDescriptorHandle emptyMultisampledTarget;
        private readonly Lazy<TimestampHeap> timestamps;
        private readonly Lazy<IndirectCommands> indirect;

        private readonly Lock objectLock = new();
        private readonly HashSet<DeviceObject> live = [];
        private List<DeviceObject> released = [];
        private List<DeviceObject> releasedSpare = [];
        private readonly List<DeviceObject> releasedWhileBound = [];
        private readonly Queue<DeviceObject> retired = new();
        private readonly Queue<(ulong Fence, IDisposable Object)> retiredNative = new();
        private readonly Queue<(ulong Fence, BufferHeap Heap, BufferRange Range)> retiredRanges = new();

        private readonly Lock freeLock = new();
        private List<IDisposable> toFree = [];
        private Task? freeing;

        private readonly Lock uploadLock = new();
        private List<Upload> uploads = [];
        private List<Upload> uploadsSpare = [];
        private readonly List<BufferBlock> uploadBlocks = [];
        private readonly List<D12.ResourceBarrier> uploadBarriers = [];

        private readonly Queue<(ulong Fence, D12.ID3D12CommandAllocator Allocator)> allocators = new();
        private readonly ulong[] frameFences = new ulong[FramesInFlight];
        private long frame;
        private ulong completed;
        private ulong lastDescriptorId;
        private int disposed;
        private DeviceLostException? lost;

        /// <summary>
        /// Folder for compiled pipelines, or null to keep them in memory only. Applies to devices created after it is set.
        /// </summary>
        public static string? PipelineCacheFolder { get; set; }

        /// <summary>Problems that Direct3D 11 would have hidden, such as a draw left out because its pipeline is invalid.</summary>
        public static event Action<string>? Diagnostic;

        public DeviceContext ImmediateContext { get; }
        public AdapterInformation Adapter { get; }
        public DriverType DriverType { get; }
        public bool IsDisposed => Volatile.Read(ref disposed) != 0;
        public bool IsDebug { get; }

        /// <summary>The ID3D12Device.</summary>
        public IntPtr NativePointer => IsDisposed ? IntPtr.Zero : Native.NativePointer;

        /// <summary>The ID3D12CommandQueue that everything is submitted to.</summary>
        public IntPtr CommandQueuePointer => IsDisposed ? IntPtr.Zero : Queue.NativePointer;

        /// <summary>Set once the device is lost, with the reason the driver gave.</summary>
        public DeviceLostException? Lost => lost;

        internal TimestampHeap Timestamps => timestamps.Value;

        /// <summary>The value the fence gets when the commands being recorded now have finished.</summary>
        internal ulong CurrentFence { get; private set; } = 1;

        public Device(DriverType driverType, DeviceCreationFlags flags = DeviceCreationFlags.None) : this(driverType, flags, 65536, DescriptorRing.MaximumSize)
        {
        }

        /// <param name="accepts">Leaves out hardware adapters, eg to get another one than the first.</param>
        internal Device(DriverType driverType, DeviceCreationFlags flags, int descriptorRingSize, int descriptorRingMaximum, Func<AdapterDescription1, bool>? accepts = null)
        {
            DriverType = driverType;
            IsDebug = PrepareDebugLayer((flags & DeviceCreationFlags.Debug) != 0);
            Factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
            adapter = SelectAdapter(Factory, driverType, accepts);
            D12.D3D12.D3D12CreateDevice(adapter, Vortice.Direct3D.FeatureLevel.Level_11_0, out D12.ID3D12Device? native).CheckError();
            Native = native!;
            memoryAdapter = adapter.QueryInterfaceOrNull<IDXGIAdapter3>();
            var description = adapter.Description1;
            adapter.CheckInterfaceSupport<IDXGIDevice>(out var driverVersion);
            Adapter = new AdapterInformation(description.Description, (int)description.VendorId, (int)description.DeviceId, driverVersion,
                Native.AdapterLuid, (description.Flags & AdapterFlags.Software) != 0);
            BindingTier = Native.Options.ResourceBindingTier;
            FillsWholeTables = BindingTier < D12.ResourceBindingTier.Tier2;

            Queue = Native.CreateCommandQueue(new D12.CommandQueueDescription(D12.CommandListType.Direct, 0, D12.CommandQueueFlags.None, 0));
            fence = Native.CreateFence(0, D12.FenceFlags.None);
            ShaderViews = new DescriptorPool(Native, D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
            TargetViews = new DescriptorPool(Native, D12.DescriptorHeapType.RenderTargetView);
            DepthViews = new DescriptorPool(Native, D12.DescriptorHeapType.DepthStencilView);
            StaticBuffers = new BufferHeap(this, D12.HeapType.Default, 16 << 20);
            DynamicBuffers = new BufferHeap(this, D12.HeapType.Upload, 4 << 20);
            Staging = new StagingMemory(this, 4 << 20);
            timestamps = new Lazy<TimestampHeap>(() => new TimestampHeap(this));
            indirect = new Lazy<IndirectCommands>(() => new IndirectCommands(this));
            DefaultSampler = SamplerCore.Get(this, SamplerStateDescription.Default());
            GraphicsRoot = RootLayout.CreateGraphics(Native);
            ComputeRoot = RootLayout.CreateCompute(Native);
            Pipelines = PipelineCache.Acquire(Native, Adapter, PipelineCacheFolder);

            CreateEmptyViews();
            emptyUnordered = ShaderViews.Allocate();
            Native.CreateUnorderedAccessView(null, null, new D12.UnorderedAccessViewDescription
            {
                ViewDimension = D12.UnorderedAccessViewDimension.Buffer,
                Buffer = new D12.BufferUnorderedAccessView { NumElements = 1, StructureByteStride = 16 },
            }, emptyUnordered);
            emptyTarget = TargetViews.Allocate();
            Native.CreateRenderTargetView(null, new D12.RenderTargetViewDescription
            {
                Format = Vortice.DXGI.Format.R8G8B8A8_UNorm,
                ViewDimension = D12.RenderTargetViewDimension.Texture2D,
            }, emptyTarget);
            emptyMultisampledTarget = TargetViews.Allocate();
            Native.CreateRenderTargetView(null, new D12.RenderTargetViewDescription
            {
                Format = Vortice.DXGI.Format.R8G8B8A8_UNorm,
                ViewDimension = D12.RenderTargetViewDimension.Texture2DMultisampled,
            }, emptyMultisampledTarget);

            ImmediateContext = new DeviceContext(this, descriptorRingSize, descriptorRingMaximum);
        }

        // The native device exists once per adapter and process. Turning the debug layer on while one exists would
        // remove it, together with the devices of all other windows.
        internal static bool PrepareDebugLayer(bool wanted)
        {
            lock (debugLock)
            {
                if (wanted && !debugEnabled)
                {
                    if (createdWithoutDebug)
                    {
                        Report("The Direct3D 12 debug layer has to be requested by the first device of the process.");
                    }
                    else if (D12.D3D12.D3D12GetDebugInterface(out D12.Debug.ID3D12Debug? debug).Success)
                    {
                        using (debug)
                        {
                            debug!.EnableDebugLayer();
                        }
                        debugEnabled = true;
                    }
                }
                createdWithoutDebug |= !debugEnabled;
                return debugEnabled;
            }
        }

        private static IDXGIAdapter1 SelectAdapter(IDXGIFactory4 factory, DriverType driverType, Func<AdapterDescription1, bool>? accepts)
        {
            if (driverType == DriverType.Warp)
            {
                return factory.EnumWarpAdapter<IDXGIAdapter1>();
            }
            if (driverType != DriverType.Hardware)
            {
                throw new NotSupportedException($"There is no Direct3D 12 device of type {driverType}.");
            }
            for (uint i = 0; factory.EnumAdapters1(i, out var candidate).Success; i++)
            {
                if ((candidate!.Description1.Flags & AdapterFlags.Software) == 0
                    && (accepts == null || accepts(candidate.Description1))
                    && D12.D3D12.IsSupported(candidate, Vortice.Direct3D.FeatureLevel.Level_11_0))
                {
                    return candidate;
                }
                candidate.Dispose();
            }
            throw new NotSupportedException("No graphics adapter supports Direct3D 12.");
        }

        private void CreateEmptyViews()
        {
            foreach (var (dimension, structured) in new[]
            {
                (ShaderResourceViewDimension.Buffer, false), (ShaderResourceViewDimension.Buffer, true),
                (ShaderResourceViewDimension.Texture2D, false), (ShaderResourceViewDimension.Texture2DArray, false),
                (ShaderResourceViewDimension.Texture2DMultisampled, false), (ShaderResourceViewDimension.TextureCube, false),
            })
            {
                var native = new D12.ShaderResourceViewDescription
                {
                    Format = structured ? Vortice.DXGI.Format.Unknown : Vortice.DXGI.Format.R8G8B8A8_UNorm,
                    ViewDimension = (D12.ShaderResourceViewDimension)dimension,
                    Shader4ComponentMapping = 5768,
                };
                switch (dimension)
                {
                    case ShaderResourceViewDimension.Buffer:
                        native.Buffer.NumElements = 1;
                        native.Buffer.StructureByteStride = structured ? 16u : 0;
                        break;
                    case ShaderResourceViewDimension.Texture2D:
                        native.Texture2D.MipLevels = 1;
                        break;
                    case ShaderResourceViewDimension.Texture2DArray:
                        native.Texture2DArray.MipLevels = 1;
                        native.Texture2DArray.ArraySize = 1;
                        break;
                    case ShaderResourceViewDimension.TextureCube:
                        native.TextureCube.MipLevels = 1;
                        break;
                }
                var handle = ShaderViews.Allocate();
                Native.CreateShaderResourceView(null, native, handle);
                emptyViews.Add(((int)dimension, structured), handle);
            }
        }

        /// <summary>What a shader sees in a slot with nothing bound: zeros, as in Direct3D 11.</summary>
        internal D12.CpuDescriptorHandle EmptyView(int dimension, bool structured)
        {
            return emptyViews.TryGetValue((dimension, structured), out var handle) ? handle : emptyViews[((int)ShaderResourceViewDimension.Texture2D, false)];
        }

        internal D12.CpuDescriptorHandle EmptyUnordered => emptyUnordered;

        internal D12.CpuDescriptorHandle EmptyTarget(bool multisampled)
        {
            return multisampled ? emptyMultisampledTarget : emptyTarget;
        }

        internal ulong NextDescriptorId()
        {
            return Interlocked.Increment(ref lastDescriptorId);
        }

        /// <summary>Memory this process uses on the adapter, against what the system currently grants it.</summary>
        public VideoMemoryInformation GetVideoMemory()
        {
            if (memoryAdapter == null || IsDisposed)
            {
                return default;
            }
            var information = memoryAdapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
            return new VideoMemoryInformation((long)information.Budget, (long)information.CurrentUsage);
        }

        /// <summary>Writes new pipelines to disk. Also happens when the last device on the adapter is disposed.</summary>
        public void SavePipelineCache()
        {
            Pipelines.Save();
        }

        internal static void Report(string message)
        {
            Trace.WriteLine("Direct3D 12: " + message);
            Diagnostic?.Invoke(message);
        }

        // ---- memory ----

        internal D12.ID3D12Resource CreateNativeBuffer(long size, D12.HeapType heap, D12.ResourceFlags flags, D12.ResourceStates state, bool zeroed = false)
        {
            return CreateNative(D12.ResourceDescription.Buffer((ulong)size, flags), heap, state, null, zeroed);
        }

        internal D12.ID3D12Resource CreateNativeTexture(D12.ResourceDescription description, D12.ResourceStates state, D12.ClearValue? clear, bool zeroed)
        {
            return CreateNative(description, D12.HeapType.Default, state, clear, zeroed);
        }

        private D12.ID3D12Resource CreateNative(D12.ResourceDescription description, D12.HeapType heap, D12.ResourceStates state, D12.ClearValue? clear, bool zeroed)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            var result = Native.CreateCommittedResource(new D12.HeapProperties(heap, 0, 0), zeroed ? D12.HeapFlags.None : D12.HeapFlags.CreateNotZeroed,
                description, state, clear, out D12.ID3D12Resource? resource);
            if (result.Failure)
            {
                ThrowIfRemoved(result);
                throw new InvalidOperationException(result == Result.OutOfMemory
                    ? $"There is not enough video memory for a resource of {description.Width} x {description.Height}."
                    : $"Direct3D 12 refused a resource: {description.Dimension} {description.Width} x {description.Height}, {description.DepthOrArraySize} slices, "
                        + $"{description.MipLevels} mips, {description.Format}, {description.SampleDescription.Count} samples, {description.Flags} (0x{result.Code:X8}).");
            }
            return resource!;
        }

        // ---- lifetime ----

        internal void Track(DeviceObject item)
        {
            lock (objectLock)
            {
                live.Add(item);
            }
        }

        internal int LiveObjects
        {
            get
            {
                lock (objectLock)
                {
                    return live.Count;
                }
            }
        }

        internal void Retire(DeviceObject item)
        {
            lock (objectLock)
            {
                if (live.Contains(item))
                {
                    released.Add(item);
                }
            }
        }

        /// <summary>For native objects that the context replaces while commands still refer to them. Disposed in this order.</summary>
        internal void RetireNative(IDisposable item)
        {
            if (IsDisposed)
            {
                item.Dispose();
                return;
            }
            retiredNative.Enqueue((CurrentFence, item));
        }

        internal void RetireRange(BufferHeap heap, in BufferRange range)
        {
            retiredRanges.Enqueue((CurrentFence, heap, range));
        }

        /// <summary>
        /// Gives memory back on another thread. The driver takes a while for that, and fast camera movement replaces many
        /// textures in every frame. Only for what the GPU has finished with.
        /// </summary>
        internal void FreeLater(IDisposable? item)
        {
            if (item == null)
            {
                return;
            }
            lock (freeLock)
            {
                toFree.Add(item);
                freeing ??= Task.Run(FreeMemory);
            }
        }

        private void FreeMemory()
        {
            while (true)
            {
                List<IDisposable> batch;
                lock (freeLock)
                {
                    if (toFree.Count == 0)
                    {
                        freeing = null;
                        return;
                    }
                    batch = toFree;
                    toFree = [];
                }
                foreach (var item in batch)
                {
                    item.Dispose();
                }
            }
        }

        private void WaitForFreeMemory()
        {
            Task? running;
            lock (freeLock)
            {
                running = freeing;
            }
            running?.Wait();
        }

        /// <summary>Tags what was released with the submission that is about to be made, and destroys what the GPU has finished with.</summary>
        private void CollectRetired(ulong submission)
        {
            for (var i = releasedWhileBound.Count - 1; i >= 0; i--)
            {
                var item = releasedWhileBound[i];
                if (item.Bindings == 0)
                {
                    item.ReleaseFence = submission;
                    retired.Enqueue(item);
                    releasedWhileBound.RemoveAt(i);
                }
            }
            List<DeviceObject> incoming;
            lock (objectLock)
            {
                incoming = released;
                released = releasedSpare;
                releasedSpare = incoming;
            }
            foreach (var item in incoming)
            {
                if (item.Bindings > 0)
                {
                    releasedWhileBound.Add(item);
                }
                else
                {
                    item.ReleaseFence = submission;
                    retired.Enqueue(item);
                }
            }
            incoming.Clear();

            while (retired.TryPeek(out var oldest) && IsComplete(oldest.ReleaseFence))
            {
                Destroy(retired.Dequeue());
            }
            while (retiredNative.TryPeek(out var oldest) && IsComplete(oldest.Fence))
            {
                retiredNative.Dequeue().Object.Dispose();
            }
            while (retiredRanges.TryPeek(out var oldest) && IsComplete(oldest.Fence))
            {
                retiredRanges.Dequeue();
                oldest.Heap.Free(oldest.Range);
            }
        }

        private void Destroy(DeviceObject item)
        {
            lock (objectLock)
            {
                if (!live.Remove(item))
                {
                    return;
                }
            }
            item.Destroy();
        }

        // ---- uploads ----

        private readonly struct Upload(ResourceCore target, BufferRange range, StagingRange source, D12.PlacedSubresourceFootPrint[]? footprints, List<(int Offset, int Size)>? parts = null)
        {
            public readonly ResourceCore Target = target;

            /// <summary>Where a buffer was when this was queued. An update may have moved it since.</summary>
            public readonly BufferRange Range = range;
            public readonly StagingRange Source = source;
            public readonly D12.PlacedSubresourceFootPrint[]? Footprints = footprints;

            /// <summary>What is copied of a buffer that is in use already, or null for all of it.</summary>
            public readonly List<(int Offset, int Size)>? Parts = parts;
        }

        /// <param name="data">Null fills the buffer with zeros: its range may have belonged to another buffer before.</param>
        internal unsafe void QueueUpload(BufferCore buffer, void* data)
        {
            var staging = Staging.Allocate(buffer.Size);
            if (data != null)
            {
                NativeMemory.Copy(data, staging.Data, (nuint)buffer.Size);
            }
            else
            {
                NativeMemory.Clear(staging.Data, (nuint)buffer.Size);
            }
            Enqueue(new Upload(buffer, buffer.Range, staging, null));
        }

        /// <summary>
        /// Replaces parts of a static buffer in its place. As this runs ahead of the main list, too, nothing may have been drawn
        /// with the buffer since the last submission.
        /// </summary>
        /// <param name="data">All of the new contents.</param>
        internal unsafe void QueueUpdate(BufferCore buffer, ReadOnlySpan<byte> data, ReadOnlySpan<(int Offset, int Size)> parts)
        {
            if (buffer.Kind != BufferKind.Static || data.Length != buffer.Size)
            {
                throw new ArgumentException($"{data.Length} bytes do not replace a {buffer.Kind} buffer of {buffer.Size}.");
            }
            foreach (var (offset, size) in parts)
            {
                if (offset < 0 || size <= 0 || offset + (long)size > buffer.Size)
                {
                    throw new ArgumentOutOfRangeException(nameof(parts), $"{size} bytes at {offset} are outside the buffer of {buffer.Size} bytes.");
                }
            }
            if (parts.IsEmpty)
            {
                return;
            }
            lock (uploadLock)
            {
                // Two copies to the same place in one list have no order, so there is only one for each buffer.
                foreach (var upload in uploads)
                {
                    if (upload.Target == buffer && upload.Range.Block == buffer.Range.Block && upload.Range.Offset == buffer.Range.Offset)
                    {
                        data.CopyTo(new Span<byte>(upload.Source.Data, buffer.Size));
                        upload.Parts?.AddRange(parts);
                        return;
                    }
                }
            }
            var staging = Staging.Allocate(buffer.Size);
            data.CopyTo(new Span<byte>(staging.Data, buffer.Size));
            Enqueue(new Upload(buffer, buffer.Range, staging, null, [.. parts]));
        }

        internal void QueueUpload(TextureCore texture, in D12.ResourceDescription native, ReadOnlySpan<DataBox> data)
        {
            var subresources = texture.Description.MipLevels * texture.Description.ArraySize;
            var footprints = new D12.PlacedSubresourceFootPrint[subresources];
            var rows = new uint[subresources];
            var rowSizes = new ulong[subresources];
            Native.GetCopyableFootprints(native, 0, (uint)subresources, 0, footprints, rows, rowSizes, out var total);
            var staging = Staging.Allocate((long)total);
            for (var i = 0; i < subresources; i++)
            {
                CopyRows(data[i], staging, footprints[i], rows[i], rowSizes[i]);
            }
            Enqueue(new Upload(texture, default, staging, footprints));
        }

        internal static unsafe void CopyRows(in DataBox source, in StagingRange target, in D12.PlacedSubresourceFootPrint footprint, uint rows, ulong rowSize)
        {
            if (source.DataPointer == IntPtr.Zero)
            {
                throw new ArgumentException("A subresource has no initial data.");
            }
            var from = (byte*)source.DataPointer;
            var to = target.Data + footprint.Offset;
            var pitch = (long)footprint.Footprint.RowPitch;
            if (source.RowPitch == pitch)
            {
                // all but the last row in full, because the source may end right after its data
                NativeMemory.Copy(from, to, (nuint)((rows - 1) * pitch + (long)rowSize));
                return;
            }
            for (var row = 0L; row < rows; row++)
            {
                NativeMemory.Copy(from + row * source.RowPitch, to + row * pitch, (nuint)rowSize);
            }
        }

        private void Enqueue(in Upload upload)
        {
            upload.Target.AddReference();
            lock (uploadLock)
            {
                uploads.Add(upload);
            }
        }

        /// <summary>
        /// Records the initial data of everything created since the last submission into a list that runs ahead of the
        /// main one, so nothing in that one has to know about it.
        /// </summary>
        private unsafe bool RecordUploads(D12.ID3D12GraphicsCommandList commands, ulong submission, out D12.ID3D12CommandAllocator? allocator)
        {
            allocator = null;
            List<Upload> batch;
            lock (uploadLock)
            {
                if (uploads.Count == 0)
                {
                    return false;
                }
                batch = uploads;
                uploads = uploadsSpare;
                uploadsSpare = batch;
            }
            allocator = RentAllocator();
            commands.Reset(allocator);
            foreach (var upload in batch)
            {
                // waits for the draws of the last submission, which may read these
                if (upload.Parts != null && !uploadBlocks.Contains(upload.Range.Block))
                {
                    uploadBlocks.Add(upload.Range.Block);
                    uploadBarriers.Add(D12.ResourceBarrier.BarrierTransition(upload.Range.Block.Resource, D12.ResourceStates.Common, D12.ResourceStates.CopyDest));
                }
            }
            if (uploadBarriers.Count > 0)
            {
                commands.ResourceBarrier(CollectionsMarshal.AsSpan(uploadBarriers));
                uploadBarriers.Clear();
            }
            foreach (var upload in batch)
            {
                var staging = upload.Source;
                if (upload.Target is BufferCore buffer)
                {
                    var block = upload.Range.Block;
                    var target = block?.Resource ?? buffer.Native!;
                    foreach (var (offset, size) in upload.Parts ?? [(0, buffer.Size)])
                    {
                        commands.CopyBufferRegion(target, (ulong)(upload.Range.Offset + offset), staging.Page.Resource, (ulong)(staging.Offset + offset), (ulong)size);
                    }
                    if (block == null)
                    {
                        AddUploadBarrier(target, D12.ResourceStates.Common);
                    }
                    else if (!uploadBlocks.Contains(block))
                    {
                        uploadBlocks.Add(block);
                    }
                }
                else
                {
                    var target = upload.Target.Native!;
                    for (var i = 0; i < upload.Footprints!.Length; i++)
                    {
                        var footprint = upload.Footprints[i];
                        footprint.Offset += (ulong)staging.Offset;
                        commands.CopyTextureRegion(new D12.TextureCopyLocation(target, (uint)i), 0, 0, 0, new D12.TextureCopyLocation(staging.Page.Resource, footprint));
                    }
                    AddUploadBarrier(target, StateTracker.ShaderRead);
                }
                Staging.Recorded(staging, submission);
                upload.Target.Release();
            }
            batch.Clear();
            foreach (var block in uploadBlocks)
            {
                AddUploadBarrier(block.Resource, D12.ResourceStates.Common);
            }
            uploadBlocks.Clear();
            commands.ResourceBarrier(CollectionsMarshal.AsSpan(uploadBarriers));
            uploadBarriers.Clear();
            commands.Close();
            return true;
        }

        // The copy itself moved the resource out of the common state it is created in and returns to after each submission.
        private void AddUploadBarrier(D12.ID3D12Resource resource, D12.ResourceStates state)
        {
            uploadBarriers.Add(D12.ResourceBarrier.BarrierTransition(resource, D12.ResourceStates.CopyDest, state));
        }

        // ---- submission ----

        internal D12.ID3D12CommandAllocator RentAllocator()
        {
            if (allocators.TryPeek(out var oldest) && IsComplete(oldest.Fence))
            {
                allocators.Dequeue();
                oldest.Allocator.Reset();
                return oldest.Allocator;
            }
            return Native.CreateCommandAllocator(D12.CommandListType.Direct);
        }

        private readonly D12.ID3D12CommandList[] single = new D12.ID3D12CommandList[1];
        private readonly D12.ID3D12CommandList[] pair = new D12.ID3D12CommandList[2];
        private D12.ID3D12GraphicsCommandList? uploadCommands;

        internal ulong Submit(D12.ID3D12GraphicsCommandList commands, D12.ID3D12CommandAllocator allocator)
        {
            ThrowIfLost();
            var submission = CurrentFence;
            if (uploadCommands == null)
            {
                var first = RentAllocator();
                uploadCommands = Native.CreateCommandList<D12.ID3D12GraphicsCommandList>(0, D12.CommandListType.Direct, first, null);
                uploadCommands.Close();
                allocators.Enqueue((0, first));
            }
            if (RecordUploads(uploadCommands, submission, out var uploadAllocator))
            {
                pair[0] = uploadCommands;
                pair[1] = commands;
                Execute(pair);
                allocators.Enqueue((submission, uploadAllocator!));
            }
            else
            {
                single[0] = commands;
                Execute(single);
            }
            allocators.Enqueue((submission, allocator));
            var result = Queue.Signal(fence, submission);
            if (result.Failure)
            {
                ThrowIfRemoved(result);
                result.CheckError();
            }
            CurrentFence = submission + 1;
            CollectRetired(submission);
            Staging.Trim();
            if (submission > MaximumOpenSubmissions)
            {
                WaitFor(submission - MaximumOpenSubmissions);
            }
            return submission;
        }

        private void Execute(D12.ID3D12CommandList[] lists)
        {
            if (!Adapter.IsSoftware)
            {
                Queue.ExecuteCommandLists(lists);
                return;
            }
            // The software adapter compiles its shaders in here, and crashes when two queues do that at the same time.
            lock (softwareLock)
            {
                Queue.ExecuteCommandLists(lists);
            }
        }

        internal bool IsComplete(ulong value)
        {
            if (value <= completed)
            {
                return true;
            }
            var current = fence.CompletedValue;
            if (current == ulong.MaxValue)
            {
                // A removed device completes everything. The next submission or wait reports it.
                return true;
            }
            completed = current;
            return value <= current;
        }

        internal void WaitFor(ulong value)
        {
            if (value >= CurrentFence)
            {
                throw new InvalidOperationException("Cannot wait for commands that were not submitted.");
            }
            if (!IsComplete(value))
            {
                fence.SetEventOnCompletion(value, fenceEvent).CheckError();
                while (!fenceEvent.WaitOne(1000))
                {
                    ThrowIfLost();
                    if (IsComplete(value))
                    {
                        break;
                    }
                }
            }
            ThrowIfLost();
        }

        /// <summary>Lets the CPU record one frame while the GPU works on the one before, and no more.</summary>
        internal void EndFrame()
        {
            frameFences[frame % FramesInFlight] = CurrentFence - 1;
            frame++;
            WaitFor(frameFences[frame % FramesInFlight]);
        }

        internal ulong LastSubmission => CurrentFence - 1;

        // ---- loss ----

        /// <summary>Throws if the device was removed, hung or reset, with the reason.</summary>
        internal void ThrowIfLost()
        {
            if (lost != null)
            {
                throw lost;
            }
            if (fence.CompletedValue == ulong.MaxValue)
            {
                ThrowIfRemoved(Vortice.DXGI.ResultCode.DeviceRemoved);
            }
        }

        /// <summary>For a call that failed: once a device is lost, calls also fail with codes that do not say so.</summary>
        internal void ThrowIfRemoved(Result result)
        {
            var reason = Native.DeviceRemovedReason;
            if (reason.Success)
            {
                if (result != Vortice.DXGI.ResultCode.DeviceRemoved && result != Vortice.DXGI.ResultCode.DeviceReset && result != Vortice.DXGI.ResultCode.DeviceHung)
                {
                    return;
                }
                reason = result;
            }
            string text;
            if (reason == Vortice.DXGI.ResultCode.DeviceHung)
            {
                text = "the GPU stopped responding to the commands it was given (hung)";
            }
            else if (reason == Vortice.DXGI.ResultCode.DeviceReset)
            {
                text = "the GPU was reset because of a bad command (reset)";
            }
            else if (reason == Vortice.DXGI.ResultCode.DriverInternalError)
            {
                text = "the graphics driver had an internal error (driver error)";
            }
            else if (reason == Vortice.DXGI.ResultCode.DeviceRemoved)
            {
                text = "the adapter was removed, disabled or its driver was updated (removed)";
            }
            else
            {
                text = "unknown reason";
            }
            lost = new DeviceLostException(reason.Code, $"{text}, 0x{reason.Code:X8} on {Adapter.Description}");
            Report(lost.Message);
            throw lost;
        }

        // ---- debug layer ----

        /// <summary>Errors and warnings of the debug layer since the last call. They come from every device on the adapter.</summary>
        internal List<string> TakeDebugMessages()
        {
            var messages = new List<string>();
            using var queue = Native.QueryInterfaceOrNull<D12.Debug.ID3D12InfoQueue>();
            if (queue != null)
            {
                for (ulong i = 0; i < queue.NumStoredMessages; i++)
                {
                    var message = queue.GetMessage(i);
                    if (message.Severity <= D12.Debug.MessageSeverity.Warning)
                    {
                        messages.Add($"{message.Severity} {message.Id}: {message.Description}");
                    }
                }
                queue.ClearStoredMessages();
            }
            return messages;
        }

        /// <summary>Waits for the GPU and frees everything that was created from the device, including what was never disposed.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }
            try
            {
                if (lost == null)
                {
                    ImmediateContext.Finish();
                    WaitFor(LastSubmission);
                }
            }
            catch (DeviceLostException)
            {
                // nothing runs any more, so everything can be freed at once
            }
            ImmediateContext.DisposeResources();
            DeviceObject[] remaining;
            lock (objectLock)
            {
                remaining = [.. live];
                live.Clear();
                released.Clear();
            }
            foreach (var item in remaining)
            {
                item.Destroy();
            }
            foreach (var (_, item) in retiredNative)
            {
                item.Dispose();
            }
            retiredNative.Clear();
            if (timestamps.IsValueCreated)
            {
                timestamps.Value.Dispose();
            }
            if (indirect.IsValueCreated)
            {
                indirect.Value.Dispose();
            }
            StaticBuffers.Dispose();
            DynamicBuffers.Dispose();
            Staging.Dispose();
            foreach (var (_, allocator) in allocators)
            {
                allocator.Dispose();
            }
            allocators.Clear();
            uploadCommands?.Dispose();
            ShaderViews.Dispose();
            TargetViews.Dispose();
            DepthViews.Dispose();
            Pipelines.Release();
            GraphicsRoot.Dispose();
            ComputeRoot.Dispose();
            WaitForFreeMemory();
            fence.Dispose();
            Queue.Dispose();
            fenceEvent.Dispose();
            Native.Dispose();
            memoryAdapter?.Dispose();
            adapter.Dispose();
            Factory.Dispose();
        }
    }
}
