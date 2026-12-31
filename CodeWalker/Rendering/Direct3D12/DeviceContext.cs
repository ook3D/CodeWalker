using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    [Flags]
    internal enum Changes
    {
        None = 0,
        Pipeline = 1,
        Targets = 2,
        Viewport = 4,
        Topology = 8,
        Vertices = 16,
        Indices = 32,
        BlendFactor = 64,
        StencilReference = 128,
        All = 255,
    }

    /// <summary>
    /// Records draws the way the immediate context of Direct3D 11 took them: state is set piece by piece, and what the
    /// next draw needs of it goes into the command list just before that draw.
    /// </summary>
    public sealed unsafe class DeviceContext : IDisposable
    {
        private const long UploadsBeforeSubmit = 256L << 20;
        private const int EmptyConstantsSize = 65536;
        private const int MaximumDescriptorsPerDraw = RootLayout.VertexResources + RootLayout.PixelResources;

        private readonly D12.ID3D12Device native;
        private readonly D12.ID3D12GraphicsCommandList commands;
        private D12.ID3D12CommandAllocator allocator;
        private readonly UploadRing constants;
        private readonly DescriptorRing descriptors;
        private readonly SamplerTables samplerTables;
        private TextureSlots? textureSlots;
        private readonly D12.ID3D12Resource emptyConstants;
        private readonly ulong emptyConstantsAddress;
        private readonly Dictionary<PipelineKey, D12.ID3D12PipelineState?> pipelines = [];
        private readonly Dictionary<int, D12.ID3D12PipelineState?> computePipelines = [];
        private readonly List<QueryCore> endedQueries = [];
        private readonly List<ResourceCore> usedBuffers = [];
        private readonly D12.CpuDescriptorHandle[] tableSources = new D12.CpuDescriptorHandle[RootLayout.PixelResources];

        private PipelineKey currentKey;
        private D12.ID3D12PipelineState? currentPipeline;
        private bool pipelineSet;
        private bool computeRootSet;
        private long checkedVersion = -1;
        private bool isDisposed;

        internal Changes Changed = Changes.All;
        internal readonly StateTracker States;

        public Device Device { get; }
        public InputAssemblerStage InputAssembler { get; }
        public VertexShaderStage VertexShader { get; }
        public PixelShaderStage PixelShader { get; }
        public ComputeShaderStage ComputeShader { get; }
        public RasterizerStage Rasterizer { get; }
        public OutputMergerStage OutputMerger { get; }

        public bool IsDisposed => isDisposed || Device.IsDisposed;

        /// <summary>The ID3D12GraphicsCommandList that is being recorded.</summary>
        public IntPtr NativePointer => IsDisposed ? IntPtr.Zero : commands.NativePointer;

        /// <summary>Draws left out because their pipeline could not be created, since the device was made.</summary>
        public long SkippedDraws { get; private set; }

        internal int ConstantPages => constants.PageCount;
        internal int DescriptorRingSize => descriptors.Size;
        internal int SamplerTableCount => samplerTables.Count;
        internal long DescriptorTablesWritten { get; private set; }

        internal DeviceContext(Device device, int descriptorRingSize, int descriptorRingMaximum)
        {
            Device = device;
            native = device.Native;
            InputAssembler = new InputAssemblerStage(this);
            VertexShader = new VertexShaderStage(this);
            PixelShader = new PixelShaderStage(this);
            ComputeShader = new ComputeShaderStage(this);
            Rasterizer = new RasterizerStage(this);
            OutputMerger = new OutputMergerStage(this);
            constants = new UploadRing(device, 2 << 20);
            descriptors = new DescriptorRing(device, descriptorRingSize, descriptorRingMaximum);
            samplerTables = new SamplerTables(device);
            emptyConstants = device.CreateNativeBuffer(EmptyConstantsSize, D12.HeapType.Upload, D12.ResourceFlags.None, D12.ResourceStates.GenericRead, zeroed: true);
            emptyConstantsAddress = emptyConstants.GPUVirtualAddress;
            allocator = device.RentAllocator();
            commands = native.CreateCommandList<D12.ID3D12GraphicsCommandList>(0, D12.CommandListType.Direct, allocator, null);
            States = new StateTracker(commands);
            BeginList();
        }

        /// <summary>The device owns the context and frees it. This only unbinds everything.</summary>
        public void Dispose()
        {
            if (!IsDisposed)
            {
                ClearState();
                isDisposed = true;
            }
        }

        // ---- command list ----

        private void BeginList()
        {
            SetHeaps();
            commands.SetGraphicsRootSignature(Device.GraphicsRoot);
            commands.RSSetScissorRect(new Vortice.RawRect(0, 0, 16384, 16384));
            Changed = Changes.All;
            pipelineSet = false;
            computeRootSet = false;
            checkedVersion = -1;
            VertexShader.Invalidate();
            PixelShader.Invalidate();
            ComputeShader.Invalidate();
        }

        private void SetHeaps()
        {
            commands.SetDescriptorHeaps([descriptors.Heap, samplerTables.Heap]);
        }

        // Every table points into the heap that was replaced.
        private void HeapsReplaced()
        {
            SetHeaps();
            foreach (CommonShaderStage stage in (ReadOnlySpan<CommonShaderStage>)[VertexShader, PixelShader, ComputeShader])
            {
                stage.ResourcesChanged = uint.MaxValue;
                stage.TableSlots = 0;
                stage.TableShader = null;
                stage.SamplersChanged = true;
            }
        }

        /// <summary>Sends everything recorded so far to the GPU and starts over with the same state bound.</summary>
        internal ulong Submit()
        {
            Finish();
            allocator = Device.RentAllocator();
            commands.Reset(allocator, null);
            BeginList();
            return Device.LastSubmission;
        }

        /// <summary>Submits without starting another list.</summary>
        internal void Finish()
        {
            Device.ThrowIfLost();
            foreach (var query in endedQueries)
            {
                Device.Timestamps.Resolve(commands, query.Slot);
            }
            endedQueries.Clear();
            States.Flush();
            commands.Close();
            var submission = Device.Submit(commands, allocator);
            descriptors.Submitted(submission);
            constants.Trim();
            // Buffers return to the common state on their own between submissions, textures stay as they are.
            foreach (var buffer in usedBuffers)
            {
                buffer.State = D12.ResourceStates.Common;
                buffer.UnorderedWrites = false;
            }
            usedBuffers.Clear();
        }

        internal void DisposeResources()
        {
            isDisposed = true;
            commands.Dispose();
            allocator.Dispose();
            constants.Dispose();
            descriptors.Dispose();
            textureSlots?.Dispose();
            samplerTables.Dispose();
            emptyConstants.Dispose();
        }

        public void Flush()
        {
            Submit();
        }

        public void ClearState()
        {
            InputAssembler.Clear();
            VertexShader.Clear();
            PixelShader.Clear();
            ComputeShader.Clear();
            Rasterizer.Clear();
            OutputMerger.Clear();
        }

        // A few hundred megabytes of updates in one frame are better started early than kept in memory twice.
        private void SubmitIfLarge()
        {
            if (constants.BytesInSubmission > UploadsBeforeSubmit)
            {
                Submit();
            }
        }

        // ---- hazards ----

        internal void ShaderChanged(CommonShaderStage stage)
        {
            if (stage.Kind != ShaderKind.Compute)
            {
                Changed |= Changes.Pipeline;
            }
        }

        internal bool IsWrittenByOutput(ShaderResourceViewCore view)
        {
            foreach (var unordered in ComputeShader.Unordered)
            {
                if (unordered?.Resource == view.Resource)
                {
                    return true;
                }
            }
            for (var i = 0; i < OutputMerger.TargetCount; i++)
            {
                if (OutputMerger.Targets[i] is { } target && target.Resource == view.Resource && target.Range.Overlaps(view.Range))
                {
                    return true;
                }
            }
            return OutputMerger.Depth is { } depth && depth.Resource == view.Resource && depth.Writes(view.Range);
        }

        internal void UnbindFromShaders(ViewCore output)
        {
            if (output.Resource.ShaderBindings == 0)
            {
                return;
            }
            foreach (CommonShaderStage stage in (ReadOnlySpan<CommonShaderStage>)[VertexShader, PixelShader, ComputeShader])
            {
                for (var i = 0; i < stage.Resources.Length; i++)
                {
                    if (stage.Resources[i] is { } view && view.Resource == output.Resource && IsWrittenByOutput(view))
                    {
                        stage.SetResource(i, null);
                    }
                }
            }
        }

        internal void UnbindUnordered(ResourceCore resource)
        {
            for (var i = 0; i < ComputeShader.Unordered.Length; i++)
            {
                if (ComputeShader.Unordered[i]?.Resource == resource)
                {
                    ComputeShader.SetUnorderedAccessView(i, null);
                }
            }
        }

        // ---- draws ----

        public void Draw(int vertexCount, int startVertexLocation)
        {
            if (vertexCount > 0 && PrepareDraw(false))
            {
                commands.DrawInstanced((uint)vertexCount, 1, (uint)startVertexLocation, 0);
            }
        }

        public void DrawIndexed(int indexCount, int startIndexLocation, int baseVertexLocation)
        {
            if (indexCount > 0 && PrepareDraw(true))
            {
                commands.DrawIndexedInstanced((uint)indexCount, 1, (uint)startIndexLocation, baseVertexLocation, 0);
            }
        }

        public void DrawInstanced(int vertexCountPerInstance, int instanceCount, int startVertexLocation, int startInstanceLocation)
        {
            if (vertexCountPerInstance > 0 && instanceCount > 0 && PrepareDraw(false))
            {
                commands.DrawInstanced((uint)vertexCountPerInstance, (uint)instanceCount, (uint)startVertexLocation, (uint)startInstanceLocation);
            }
        }

        public void DrawIndexedInstanced(int indexCountPerInstance, int instanceCount, int startIndexLocation, int baseVertexLocation, int startInstanceLocation)
        {
            if (indexCountPerInstance > 0 && instanceCount > 0 && PrepareDraw(true))
            {
                commands.DrawIndexedInstanced((uint)indexCountPerInstance, (uint)instanceCount, (uint)startIndexLocation, baseVertexLocation, (uint)startInstanceLocation);
            }
        }

        /// <summary>An indexed draw with what is bound, whose counts a shader has written.</summary>
        /// <param name="offset">In bytes, of the five numbers in the buffer.</param>
        /// <returns>False if nothing could be drawn.</returns>
        internal bool DrawIndexedIndirect(Buffer arguments, int offset)
        {
            if (offset < 0 || offset + IndirectCommands.PlainDrawStride > arguments.BufferCore.Size)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }
            if (!PrepareDraw(true))
            {
                return false;
            }
            RequireState(arguments, D12.ResourceStates.IndirectArgument);
            States.Flush();
            commands.ExecuteIndirect(Device.Indirect.PlainDraws, 1, arguments.BufferCore.Native!, (ulong)offset, null, 0);
            return true;
        }

        private bool PrepareDraw(bool indexed)
        {
            SubmitIfLarge();
            var vertexShader = VertexShader.Current;
            if (vertexShader == null || Rasterizer.ViewportCount == 0 || (indexed && InputAssembler.Indices == null))
            {
                return false;
            }
            ReserveDescriptors();
            var pixelShader = PixelShader.Current;
            if ((Changed & Changes.Pipeline) != 0 || !pipelineSet)
            {
                SelectPipeline(vertexShader, pixelShader);
            }
            if (currentPipeline == null)
            {
                SkippedDraws++;
                return false;
            }

            if ((VertexShader.ResourcesChanged & vertexShader.ResourceSlots) != 0)
            {
                RequireResources(VertexShader, vertexShader);
            }
            if (pixelShader != null && (PixelShader.ResourcesChanged & pixelShader.ResourceSlots) != 0)
            {
                RequireResources(PixelShader, pixelShader);
            }
            // As long as nothing changed its state, neither has anything else that is bound.
            if (States.Version != checkedVersion || (Changed & Changes.Targets) != 0)
            {
                RequireStates(vertexShader, pixelShader);
            }

            var changed = Changed;
            if (changed != Changes.None)
            {
                ApplyFixedState(changed);
                Changed = Changes.None;
            }

            SetGraphicsSamplers(vertexShader, pixelShader);
            SetConstants(VertexShader, vertexShader, RootLayout.VertexConstants);
            SetResources(VertexShader, vertexShader, RootLayout.VertexResourceTable);
            if (pixelShader != null)
            {
                SetConstants(PixelShader, pixelShader, RootLayout.PixelConstants);
                SetResources(PixelShader, pixelShader, RootLayout.PixelResourceTable);
            }
            return true;
        }

        private void RequireStates(ShaderCore vertexShader, ShaderCore? pixelShader)
        {
            for (var i = 0; i < OutputMerger.TargetCount; i++)
            {
                if (OutputMerger.Targets[i] is { } target)
                {
                    States.Require((TextureCore)target.Resource, target.Range, D12.ResourceStates.RenderTarget);
                }
            }
            if (OutputMerger.Depth is { } depth)
            {
                RequireDepth(depth, (TextureCore)depth.Resource);
            }
            RequireResources(VertexShader, vertexShader);
            if (pixelShader != null)
            {
                RequireResources(PixelShader, pixelShader);
            }
            States.Flush();
            checkedVersion = States.Version;
        }

        private void RequireDepth(DepthStencilViewCore depth, TextureCore texture)
        {
            // Depth that is only tested is usually sampled in the same draw, and one transition can allow both.
            var read = (texture.Description.BindFlags & BindFlags.ShaderResource) != 0 ? D12.ResourceStates.DepthRead | StateTracker.ShaderRead : D12.ResourceStates.DepthRead;
            var depthState = depth.ReadOnlyDepth ? read : D12.ResourceStates.DepthWrite;
            var stencilState = depth.ReadOnlyStencil ? read : D12.ResourceStates.DepthWrite;
            if (!depth.HasStencil || depthState == stencilState)
            {
                States.Require(texture, depth.Range, depthState);
            }
            else
            {
                States.Require(texture, depth.DepthRange, depthState);
                States.Require(texture, depth.StencilRange, stencilState);
            }
        }

        private void RequireResources(CommonShaderStage stage, ShaderCore shader)
        {
            for (var slots = shader.ResourceSlots; slots != 0; slots &= slots - 1)
            {
                if (stage.Resources[BitOperations.TrailingZeroCount(slots)] is not { } view)
                {
                    continue;
                }
                var resource = view.Resource;
                if ((resource.State & StateTracker.ShaderRead) == StateTracker.ShaderRead && resource.SubresourceStates == null)
                {
                    continue; // nearly always
                }
                if (resource is TextureCore texture)
                {
                    States.Require(texture, view.Range, StateTracker.ShaderRead);
                }
                else if (resource.Native != null)
                {
                    Use(resource);
                    States.Require(resource, StateTracker.ShaderRead);
                }
            }
        }

        private void Use(ResourceCore buffer)
        {
            if (buffer.State == D12.ResourceStates.Common)
            {
                usedBuffers.Add(buffer);
            }
        }

        private void ApplyFixedState(Changes changed)
        {
            if ((changed & Changes.Targets) != 0)
            {
                SetTargets();
            }
            if ((changed & Changes.Viewport) != 0)
            {
                ref readonly var viewport = ref Rasterizer.Viewport;
                commands.RSSetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height, viewport.MinDepth, viewport.MaxDepth);
            }
            if ((changed & Changes.Topology) != 0)
            {
                commands.IASetPrimitiveTopology((Vortice.Direct3D.PrimitiveTopology)InputAssembler.Topology);
            }
            if ((changed & Changes.Vertices) != 0)
            {
                var view = default(D12.VertexBufferView);
                if (InputAssembler.Vertices is { } buffer)
                {
                    view = new D12.VertexBufferView(buffer.Address + (ulong)InputAssembler.VertexOffset, (uint)(buffer.Size - InputAssembler.VertexOffset), (uint)InputAssembler.VertexStride);
                }
                commands.IASetVertexBuffers(0, 1, &view);
            }
            if ((changed & Changes.Indices) != 0 && InputAssembler.Indices is { } indices)
            {
                var view = new D12.IndexBufferView(indices.Address + (ulong)InputAssembler.IndexOffset, (uint)(indices.Size - InputAssembler.IndexOffset), Formats.Native(InputAssembler.IndexFormat));
                commands.IASetIndexBuffer(&view);
            }
            if ((changed & Changes.BlendFactor) != 0)
            {
                var factor = OutputMerger.Factor;
                commands.OMSetBlendFactor(factor.R, factor.G, factor.B, factor.A);
            }
            if ((changed & Changes.StencilReference) != 0)
            {
                commands.OMSetStencilRef((uint)OutputMerger.StencilReference);
            }
        }

        private void SetTargets()
        {
            var count = OutputMerger.TargetCount;
            var handles = stackalloc D12.CpuDescriptorHandle[OutputMergerStage.SimultaneousRenderTargetCount];
            for (var i = 0; i < count; i++)
            {
                handles[i] = OutputMerger.Targets[i]?.Handle ?? Device.EmptyTarget(GetSamples().Count > 1);
            }
            commands.OMSetRenderTargets((uint)count, handles, false, OutputMerger.Depth?.Handle);
        }

        private SampleDescription GetSamples()
        {
            for (var i = 0; i < OutputMerger.TargetCount; i++)
            {
                if (OutputMerger.Targets[i] is { } target)
                {
                    return target.Samples;
                }
            }
            return OutputMerger.Depth?.Samples ?? new SampleDescription(1, 0);
        }

        private void SetConstants(CommonShaderStage stage, ShaderCore shader, uint firstParameter)
        {
            var pending = stage.ConstantsChanged & shader.ConstantSlots;
            stage.ConstantsChanged &= ~pending;
            for (; pending != 0; pending &= pending - 1)
            {
                var slot = BitOperations.TrailingZeroCount(pending);
                var buffer = stage.Constants[slot];
                var address = buffer == null ? emptyConstantsAddress : GetConstants(buffer, shader.ConstantSizes[slot]);
                if (stage.ConstantAddresses[slot] == address)
                {
                    continue;
                }
                stage.ConstantAddresses[slot] = address;
                if (stage.Kind == ShaderKind.Compute)
                {
                    commands.SetComputeRootConstantBufferView(firstParameter + (uint)slot, address);
                }
                else
                {
                    commands.SetGraphicsRootConstantBufferView(firstParameter + (uint)slot, address);
                }
            }
        }

        /// <summary>
        /// Copies the contents into the ring the first time they are used after a change or in a new submission. A shader
        /// that declares more than the buffer holds reads zeros there, as in Direct3D 11.
        /// </summary>
        private ulong GetConstants(BufferCore buffer, int needed)
        {
            if (buffer.Source != 0)
            {
                return buffer.Source;
            }
            if (buffer.Changed || buffer.UploadedIn != Device.CurrentFence || buffer.Covered < needed)
            {
                buffer.RequiredSize = Math.Max(buffer.RequiredSize, needed);
                var target = constants.Allocate(buffer.RequiredSize, out buffer.Address);
                System.Buffer.MemoryCopy(buffer.Shadow, target, buffer.RequiredSize, buffer.Size);
                if (buffer.RequiredSize > buffer.Size)
                {
                    NativeMemory.Clear(target + buffer.Size, (nuint)(buffer.RequiredSize - buffer.Size));
                }
                buffer.Covered = buffer.RequiredSize;
                buffer.UploadedIn = Device.CurrentFence;
                buffer.Changed = false;
            }
            return buffer.Address;
        }

        /// <summary>
        /// Lets shaders read what the GPU has written in place of the contents of a constant buffer. That has to be in the
        /// state for constants for as long as it is read.
        /// </summary>
        /// <param name="address">Zero to go back to the contents.</param>
        internal void SetConstantsSource(Buffer buffer, ulong address)
        {
            var core = buffer.BufferCore;
            if (core.Source != address)
            {
                core.Source = address;
                ConstantsWritten(core);
            }
        }

        private void ConstantsWritten(BufferCore buffer)
        {
            buffer.Changed = true;
            VertexShader.ConstantsChanged |= buffer.BoundSlots[(int)ShaderKind.Vertex];
            PixelShader.ConstantsChanged |= buffer.BoundSlots[(int)ShaderKind.Pixel];
            ComputeShader.ConstantsChanged |= buffer.BoundSlots[(int)ShaderKind.Compute];
        }

        /// <summary>Finds out whether the table that is set shows what this shader needs, and sets another if not.</summary>
        private void SetResources(CommonShaderStage stage, ShaderCore shader, uint parameter)
        {
            var slots = shader.ResourceSlots;
            if (slots == 0 || (stage.TableShader == shader && (stage.ResourcesChanged & slots) == 0))
            {
                return;
            }
            stage.TableShader = shader;
            stage.ResourcesChanged &= ~slots;
            var ids = stage.TableIds;
            var stale = (slots & ~stage.TableSlots) != 0;
            for (var rest = slots; rest != 0; rest &= rest - 1)
            {
                var slot = BitOperations.TrailingZeroCount(rest);
                var view = stage.Resources[slot];
                // A view of another kind than the shader expects would be undefined, and on some hardware a crash.
                var id = view != null && view.Dimension == shader.ResourceDimensions[slot] ? view.ContentId : shader.EmptyIds[slot];
                stale |= ids[slot] != id;
                ids[slot] = id;
            }
            if (!stale)
            {
                return;
            }
            stage.TableSlots = slots;
            var count = shader.TableSize;
            for (var gaps = ~slots & ((1u << count) - 1); gaps != 0; gaps &= gaps - 1)
            {
                var slot = BitOperations.TrailingZeroCount(gaps);
                ids[slot] = shader.EmptyIds[slot];
            }
            var table = ids.AsSpan(0, count);
            if (!descriptors.TryFind(table, out var gpu))
            {
                for (var slot = 0; slot < count; slot++)
                {
                    tableSources[slot] = ids[slot] == shader.EmptyIds[slot] ? Device.EmptyView(shader.ResourceDimensions[slot], shader.StructuredResources[slot])
                        : stage.Resources[slot]!.Handle;
                }
                gpu = WriteTable(count, table);
            }
            if (stage.Kind == ShaderKind.Compute)
            {
                commands.SetComputeRootDescriptorTable(parameter, gpu);
            }
            else
            {
                commands.SetGraphicsRootDescriptorTable(parameter, gpu);
            }
        }

        private D12.GpuDescriptorHandle WriteTable(int count, ReadOnlySpan<ulong> ids)
        {
            descriptors.Allocate(count, ids, out var cpu, out var gpu);
            DescriptorTablesWritten++;
            var size = (uint)count;
            native.CopyDescriptors(1, new ReadOnlySpan<D12.CpuDescriptorHandle>(in cpu), new ReadOnlySpan<uint>(in size),
                size, tableSources.AsSpan(0, count), default, D12.DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
            return gpu;
        }

        // Done before anything of a draw is recorded, because this may start another list or set another heap.
        private void ReserveDescriptors()
        {
            if (descriptors.HasRoom(MaximumDescriptorsPerDraw))
            {
                return;
            }
            if (descriptors.TryGrow())
            {
                HeapsReplaced();
            }
            else
            {
                Device.WaitFor(Submit());
                if (!descriptors.HasRoom(MaximumDescriptorsPerDraw))
                {
                    throw new InvalidOperationException("The descriptor ring is too small for a single draw.");
                }
            }
        }

        private void SetGraphicsSamplers(ShaderCore vertexShader, ShaderCore? pixelShader)
        {
            // Finding room for the second table may replace the heap that the first one is in, so this goes until both are set.
            while (true)
            {
                if (vertexShader.SamplerSlots != 0 && VertexShader.SamplersChanged)
                {
                    commands.SetGraphicsRootDescriptorTable(RootLayout.VertexSamplerTable, GetSamplerTable(VertexShader));
                }
                else if (pixelShader != null && pixelShader.SamplerSlots != 0 && PixelShader.SamplersChanged)
                {
                    commands.SetGraphicsRootDescriptorTable(RootLayout.PixelSamplerTable, GetSamplerTable(PixelShader));
                }
                else
                {
                    return;
                }
            }
        }

        private D12.GpuDescriptorHandle GetSamplerTable(CommonShaderStage stage)
        {
            var table = samplerTables.Get(stage.Samplers, out var replaced);
            if (replaced)
            {
                HeapsReplaced();
            }
            stage.SamplersChanged = false;
            return table;
        }

        // ---- pipelines ----

        private void SelectPipeline(ShaderCore vertexShader, ShaderCore? pixelShader)
        {
            // A shader may read further into a buffer than the one before it did.
            RecheckConstantSizes(VertexShader, vertexShader);
            if (pixelShader != null)
            {
                RecheckConstantSizes(PixelShader, pixelShader);
            }

            var topology = InputAssembler.Topology;
            var strip = topology is PrimitiveTopology.LineStrip or PrimitiveTopology.TriangleStrip
                ? InputAssembler.Indices == null ? 0 : InputAssembler.IndexFormat == Format.R32_UInt ? 2 : 1 : 0;
            var key = GetPipelineKey(vertexShader.Id, pixelShader?.Id ?? 0, InputAssembler.Layout, GetTopologyType(topology), strip);
            if (pipelineSet && key == currentKey)
            {
                return;
            }
            if (!pipelines.TryGetValue(key, out var pipeline))
            {
                pipeline = CreatePipeline(vertexShader, pixelShader, GetTopologyType(topology), strip);
                pipelines.Add(key, pipeline);
            }
            currentKey = key;
            currentPipeline = pipeline;
            pipelineSet = true;
            if (pipeline != null)
            {
                commands.SetPipelineState(pipeline);
            }
        }

        /// <summary>With the targets and states that are bound.</summary>
        private PipelineKey GetPipelineKey(int vertexShader, int pixelShader, InputLayoutCore? layout, D12.PrimitiveTopologyType topology, int strip)
        {
            ulong formats = 0;
            for (var i = 0; i < OutputMerger.TargetCount; i++)
            {
                if (OutputMerger.Targets[i] is { } target)
                {
                    formats |= (ulong)target.Description.Format << (8 * i);
                }
            }
            var depth = OutputMerger.Depth;
            var samples = GetSamples();
            return new PipelineKey(
                (ulong)vertexShader | (ulong)pixelShader << 16 | (ulong)(layout?.Id ?? 0) << 32 | (ulong)(OutputMerger.Blend?.Id ?? 0) << 48,
                (ulong)(Rasterizer.Current?.Id ?? 0) | (ulong)(OutputMerger.DepthStencil?.Id ?? 0) << 16 | (ulong)(depth?.Description.Format ?? 0) << 32
                    | (ulong)(depth?.Description.Flags ?? 0) << 40 | (ulong)samples.Count << 42 | (ulong)samples.Quality << 48
                    | (ulong)topology << 56 | (ulong)strip << 60,
                formats, OutputMerger.SampleMask);
        }

        private static D12.PrimitiveTopologyType GetTopologyType(PrimitiveTopology topology)
        {
            return topology switch
            {
                PrimitiveTopology.LineList or PrimitiveTopology.LineStrip => D12.PrimitiveTopologyType.Line,
                PrimitiveTopology.TriangleList or PrimitiveTopology.TriangleStrip => D12.PrimitiveTopologyType.Triangle,
                PrimitiveTopology.PointList => D12.PrimitiveTopologyType.Point,
                _ => throw new NotSupportedException($"Primitive topology {topology} is not supported."),
            };
        }

        private static void RecheckConstantSizes(CommonShaderStage stage, ShaderCore shader)
        {
            for (var slots = shader.ConstantSlots & ~stage.ConstantsChanged; slots != 0; slots &= slots - 1)
            {
                var slot = BitOperations.TrailingZeroCount(slots);
                if (stage.Constants[slot] is { } buffer && buffer.Covered < shader.ConstantSizes[slot])
                {
                    stage.ConstantsChanged |= 1u << slot;
                }
            }
        }

        private D12.ID3D12PipelineState? CreatePipeline(ShaderCore vertexShader, ShaderCore? pixelShader, D12.PrimitiveTopologyType topology, int strip)
        {
            var description = DescribePipeline(Device.GraphicsRoot, vertexShader.Bytecode, pixelShader?.Bytecode, pixelShader?.Outputs ?? 0, InputAssembler.Layout, topology, strip, out var state);
            var name = PipelineCache.GetName([vertexShader.Key, pixelShader?.Key ?? "", .. state]);
            return CreatePipeline(name, $"vertex shader {vertexShader.Key[..12]}, pixel shader {pixelShader?.Key[..12] ?? "none"}, {topology}, targets {string.Join(" ", description.RenderTargetFormats)}, depth {description.DepthStencilFormat}, {description.SampleDescription.Count} samples",
                library => library.LoadGraphicsPipeline(name, description), () => native.CreateGraphicsPipelineState(description));
        }

        /// <summary>With the targets and states that are bound.</summary>
        /// <param name="state">All of it but the shaders, for the name.</param>
        private D12.GraphicsPipelineStateDescription DescribePipeline(D12.ID3D12RootSignature root, byte[] vertexShader, byte[]? pixelShader, uint outputs, InputLayoutCore? layout,
            D12.PrimitiveTopologyType topology, int strip, out string[] state)
        {
            var samples = GetSamples();
            var blend = OutputMerger.Blend ?? BlendCore.Get(Device, BlendStateDescription.Default());
            var rasterizer = Rasterizer.Current ?? RasterizerCore.Get(Device, RasterizerStateDescription.Default());
            var depthStencil = OutputMerger.DepthStencil ?? DepthStencilCore.Get(Device, DepthStencilStateDescription.Default());
            var formats = new Vortice.DXGI.Format[OutputMerger.TargetCount];
            uint bound = 0;
            for (var i = 0; i < formats.Length; i++)
            {
                if (OutputMerger.Targets[i] is { } target)
                {
                    formats[i] = Formats.Native(target.Description.Format);
                    bound |= 1u << i;
                }
            }
            var depth = OutputMerger.Depth;
            var description = new D12.GraphicsPipelineStateDescription
            {
                RootSignature = root,
                VertexShader = vertexShader,
                PixelShader = pixelShader ?? ReadOnlyMemory<byte>.Empty,
                BlendState = blend.ToNative(bound & outputs),
                SampleMask = OutputMerger.SampleMask,
                RasterizerState = rasterizer.ToNative(),
                DepthStencilState = depthStencil.ToNative(depth),
                InputLayout = new D12.InputLayoutDescription(layout?.Elements ?? []),
                IndexBufferStripCutValue = (D12.IndexBufferStripCutValue)strip,
                PrimitiveTopologyType = topology,
                RenderTargetFormats = formats,
                DepthStencilFormat = depth == null ? Vortice.DXGI.Format.Unknown : Formats.Native(depth.Description.Format),
                SampleDescription = new Vortice.DXGI.SampleDescription((uint)samples.Count, (uint)samples.Quality),
            };
            var target0 = new KeyWriter().Add((int)topology).Add(strip).Add(samples.Count).Add(samples.Quality).Add(unchecked((int)OutputMerger.SampleMask))
                .Add((int)description.DepthStencilFormat).Add((int)(depth?.Description.Flags ?? 0));
            foreach (var format in formats)
            {
                target0.Add((int)format);
            }
            state = [layout?.Key ?? "", blend.Key, rasterizer.Key, depthStencil.Key, target0.ToString()];
            return description;
        }

        private D12.ID3D12PipelineState? CreatePipeline(string name, string what, Func<D12.ID3D12PipelineLibrary, D12.ID3D12PipelineState> load, Func<D12.ID3D12PipelineState> compile)
        {
            try
            {
                return Device.Pipelines.Get(name, load, compile);
            }
            catch (SharpGen.Runtime.SharpGenException ex)
            {
                Device.ThrowIfRemoved(ex.ResultCode);
                Device.Report($"A pipeline was refused, and draws with it are left out ({what}): 0x{ex.ResultCode.Code:X8}{(Device.IsDebug ? ", see the debug layer messages" : "")}");
                return null;
            }
        }

        // ---- compute ----

        public void Dispatch(int threadGroupCountX, int threadGroupCountY, int threadGroupCountZ)
        {
            SubmitIfLarge();
            var shader = ComputeShader.Current;
            if (shader == null)
            {
                return;
            }
            if (!computePipelines.TryGetValue(shader.Id, out var pipeline))
            {
                var description = new D12.ComputePipelineStateDescription { RootSignature = Device.ComputeRoot, ComputeShader = shader.Bytecode };
                var name = PipelineCache.GetName(shader.Key);
                pipeline = CreatePipeline(name, "compute shader " + shader.Key[..12], library => library.LoadComputePipeline(name, description), () => native.CreateComputePipelineState(description));
                computePipelines.Add(shader.Id, pipeline);
            }
            if (pipeline == null)
            {
                SkippedDraws++;
                return;
            }
            ReserveDescriptors();
            if (!computeRootSet)
            {
                commands.SetComputeRootSignature(Device.ComputeRoot);
                computeRootSet = true;
            }
            commands.SetPipelineState(pipeline);
            pipelineSet = false;

            RequireResources(ComputeShader, shader);
            foreach (var view in ComputeShader.Unordered)
            {
                if (view != null)
                {
                    if (view.Resource is BufferCore)
                    {
                        Use(view.Resource);
                    }
                    States.RequireUnordered(view.Resource);
                }
            }
            States.Flush();

            if (shader.SamplerSlots != 0 && ComputeShader.SamplersChanged)
            {
                commands.SetComputeRootDescriptorTable(RootLayout.ComputeSamplerTable, GetSamplerTable(ComputeShader));
            }
            RecheckConstantSizes(ComputeShader, shader);
            SetConstants(ComputeShader, shader, 0);
            SetResources(ComputeShader, shader, RootLayout.ComputeResourceTable);
            for (var i = 0; i < RootLayout.ComputeUnordered; i++)
            {
                tableSources[i] = ComputeShader.Unordered[i]?.Handle ?? Device.EmptyUnordered;
            }
            commands.SetComputeRootDescriptorTable(RootLayout.ComputeUnorderedTable, WriteTable(RootLayout.ComputeUnordered, default));
            commands.Dispatch((uint)threadGroupCountX, (uint)threadGroupCountY, (uint)threadGroupCountZ);
        }

        /// <summary>
        /// Lets code outside the layer record into the command list, such as the upscaler SDKs. It gets the inputs as
        /// NonPixelShaderResource and the output as UnorderedAccess, and has to leave them like that. What it binds does
        /// not matter, as the next draw sets everything again.
        /// </summary>
        internal bool RecordExternal(ReadOnlySpan<Resource> inputs, Resource? output, Func<IntPtr, bool> record)
        {
            SubmitIfLarge();
            foreach (var input in inputs)
            {
                States.RequireExactly(input.Core, D12.ResourceStates.NonPixelShaderResource);
            }
            if (output != null)
            {
                States.RequireUnordered(output.Core);
            }
            States.Flush();
            var recorded = record(commands.NativePointer);
            BeginList();
            return recorded;
        }

        // ---- commands recorded beside this class ----

        /// <summary>Textures that shaders pick by number. The first use makes room for them in the descriptor heap.</summary>
        internal TextureSlots Textures
        {
            get
            {
                if (textureSlots == null)
                {
                    textureSlots = new TextureSlots(Device, descriptors);
                    HeapsReplaced();
                }
                return textureSlots;
            }
        }

        /// <summary>Stays valid until the next draw or dispatch of this class, which may replace the heap.</summary>
        internal D12.GpuDescriptorHandle TextureTable
        {
            get
            {
                _ = Textures;
                return descriptors.Heap.GetGPUDescriptorHandleForHeapStart();
            }
        }

        /// <summary>
        /// Gives out the command list for work with its own root signature and pipelines. Until <see cref="EndExplicit"/>
        /// nothing else of this class may be used but the methods in this section.
        /// </summary>
        internal D12.ID3D12GraphicsCommandList BeginExplicit()
        {
            SubmitIfLarge();
            return commands;
        }

        /// <summary>What is bound in the command list is unknown now, so the next draw sets all of it again.</summary>
        internal void EndExplicit()
        {
            BeginList();
        }

        /// <summary>The barrier goes into the command list with the next <see cref="StateTracker.Flush"/>.</summary>
        internal void RequireState(Buffer buffer, D12.ResourceStates state)
        {
            ObjectDisposedException.ThrowIf(buffer.IsDisposed, buffer);
            Use(buffer.Core);
            if (state == D12.ResourceStates.UnorderedAccess)
            {
                States.RequireUnordered(buffer.Core);
            }
            else
            {
                States.Require(buffer.Core, state);
            }
        }

        /// <summary>Makes the bound depth buffer the only target.</summary>
        internal void SetDepthTarget()
        {
            var depth = OutputMerger.Depth ?? throw new InvalidOperationException("No depth buffer is bound.");
            RequireDepth(depth, (TextureCore)depth.Resource);
            States.Flush();
            commands.OMSetRenderTargets(0, ReadOnlySpan<D12.CpuDescriptorHandle>.Empty, false, depth.Handle);
        }

        /// <summary>Sets the bound targets and the viewport.</summary>
        internal void SetAllTargets()
        {
            for (var i = 0; i < OutputMerger.TargetCount; i++)
            {
                if (OutputMerger.Targets[i] is { } target)
                {
                    States.Require((TextureCore)target.Resource, target.Range, D12.ResourceStates.RenderTarget);
                }
            }
            if (OutputMerger.Depth is { } depth)
            {
                RequireDepth(depth, (TextureCore)depth.Resource);
            }
            States.Flush();
            SetTargets();
            ref readonly var viewport = ref Rasterizer.Viewport;
            commands.RSSetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height, viewport.MinDepth, viewport.MaxDepth);
        }

        /// <summary>The barrier goes into the command list with the next <see cref="StateTracker.Flush"/>.</summary>
        internal void RequireShaderRead(ShaderResourceView view)
        {
            var core = view.ViewCore;
            States.Require((TextureCore)core.Resource, core.Range, StateTracker.ShaderRead);
        }

        /// <summary>Has to be asked for before anything is bound, because it may replace the heap.</summary>
        internal D12.GpuDescriptorHandle GetSamplerTable(SamplerState? first, SamplerState? second)
        {
            var table = samplerTables.Get([first?.Core, second?.Core, null, null], out var replaced);
            if (replaced)
            {
                HeapsReplaced();
            }
            return table;
        }

        private readonly Dictionary<(IndirectShader, IndirectShader?, PipelineKey), D12.ID3D12PipelineState> materialPipelines = [];

        /// <summary>For triangles in the material layout of <see cref="IndirectCommands"/>, with the targets and states that are bound.</summary>
        /// <param name="pixelShader">Null if only the depth is written.</param>
        /// <exception cref="SharpGen.Runtime.SharpGenException">The driver refused the pipeline.</exception>
        internal D12.ID3D12PipelineState GetMaterialPipeline(IndirectShader vertexShader, IndirectShader? pixelShader, InputLayoutCore layout)
        {
            var key = (vertexShader, pixelShader, GetPipelineKey(0, 0, layout, D12.PrimitiveTopologyType.Triangle, 0));
            if (!materialPipelines.TryGetValue(key, out var pipeline))
            {
                var description = DescribePipeline(Device.Indirect.MaterialRoot, vertexShader.Bytecode, pixelShader?.Bytecode, pixelShader?.Outputs ?? 0, layout, D12.PrimitiveTopologyType.Triangle, 0, out var state);
                var name = PipelineCache.GetName([IndirectCommands.MaterialLayout, vertexShader.Key, pixelShader?.Key ?? "", .. state]);
                pipeline = Device.Indirect.Get(name, library => library.LoadGraphicsPipeline(name, description), () => native.CreateGraphicsPipelineState(description));
                materialPipelines.Add(key, pipeline);
            }
            return pipeline;
        }

        /// <summary>Memory for data that only the commands being recorded read.</summary>
        internal Span<byte> AllocateConstants(int size, out ulong address)
        {
            return new Span<byte>(constants.Allocate(size, out address), size);
        }

        // ---- clears and copies ----

        public void ClearRenderTargetView(RenderTargetView? renderTargetView, RawColor4 colorRGBA)
        {
            if (renderTargetView is not { IsDisposed: false })
            {
                return;
            }
            var view = renderTargetView.ViewCore;
            States.Require((TextureCore)view.Resource, view.Range, D12.ResourceStates.RenderTarget);
            States.Flush();
            commands.ClearRenderTargetView(view.Handle, new Vortice.Mathematics.Color4(colorRGBA.R, colorRGBA.G, colorRGBA.B, colorRGBA.A));
        }

        public void ClearDepthStencilView(DepthStencilView? depthStencilView, DepthStencilClearFlags clearFlags, float depth, byte stencil)
        {
            if (depthStencilView is not { IsDisposed: false })
            {
                return;
            }
            var view = depthStencilView.ViewCore;
            var flags = (D12.ClearFlags)clearFlags;
            if (!view.HasStencil)
            {
                flags &= ~D12.ClearFlags.Stencil;
            }
            if (flags == 0)
            {
                return;
            }
            States.Require((TextureCore)view.Resource, view.Range, D12.ResourceStates.DepthWrite);
            States.Flush();
            commands.ClearDepthStencilView(view.Handle, flags, depth, stencil);
        }

        public void CopyResource(Resource source, Resource destination)
        {
            SubmitIfLarge();
            var from = source.Core;
            var to = destination.Core;
            if (from is BufferCore fromBuffer && to is BufferCore toBuffer)
            {
                CopyBuffer(fromBuffer, toBuffer);
                return;
            }
            if (from is not TextureCore texture || to is not TextureCore target || texture.IsReadback
                || texture.Description.MipLevels != target.Description.MipLevels || texture.Description.ArraySize != target.Description.ArraySize)
            {
                throw new ArgumentException("Only resources of the same kind and layout can be copied.");
            }
            States.Require(texture, D12.ResourceStates.CopySource);
            if (!target.IsReadback)
            {
                States.Require(target, D12.ResourceStates.CopyDest);
                States.Flush();
                commands.CopyResource(target.Native!, texture.Native!);
                return;
            }
            States.Flush();
            for (var i = 0; i < target.Footprints!.Length; i++)
            {
                commands.CopyTextureRegion(new D12.TextureCopyLocation(target.Native!, target.Footprints[i]), 0, 0, 0, new D12.TextureCopyLocation(texture.Native!, (uint)i));
            }
            target.WrittenIn = Device.CurrentFence;
        }

        /// <summary>Copies part of a buffer that shaders write to the start of a readback buffer.</summary>
        internal void CopyRange(Buffer source, int offset, Buffer destination, int size)
        {
            if (source.BufferCore.Kind != BufferKind.Unordered || destination.BufferCore.Kind != BufferKind.Readback || offset < 0
                || offset + size > source.BufferCore.Size || size > destination.BufferCore.Size)
            {
                throw new ArgumentException("The range does not fit the buffers.");
            }
            RequireState(source, D12.ResourceStates.CopySource);
            States.Flush();
            commands.CopyBufferRegion(destination.BufferCore.Native!, 0, source.BufferCore.Native!, (ulong)offset, (ulong)size);
            destination.BufferCore.WrittenIn = Device.CurrentFence;
        }

        /// <summary>
        /// Replaces parts of a buffer that shaders write or read, at this point of the command list.
        /// </summary>
        /// <param name="data">All of the new contents, of which only the ranges are read.</param>
        /// <param name="ranges">Offsets and sizes in bytes.</param>
        internal void UpdateRanges(Buffer buffer, ReadOnlySpan<byte> data, ReadOnlySpan<(int Offset, int Size)> ranges)
        {
            var core = buffer.BufferCore;
            if (core.Kind != BufferKind.Unordered)
            {
                throw new NotSupportedException($"Parts of a {core.Kind} buffer cannot be updated.");
            }
            var total = 0L;
            foreach (var (offset, size) in ranges)
            {
                if (offset < 0 || size <= 0 || offset + (long)size > Math.Min(core.Size, data.Length))
                {
                    throw new ArgumentOutOfRangeException(nameof(ranges), $"{size} bytes at {offset} are outside the buffer of {core.Size} bytes.");
                }
                total += size;
            }
            if (total == 0)
            {
                return;
            }
            RequireState(buffer, D12.ResourceStates.CopyDest);
            States.Flush();
            var staging = Device.Staging.Allocate(total);
            var position = 0L;
            foreach (var (offset, size) in ranges)
            {
                data.Slice(offset, size).CopyTo(new Span<byte>(staging.Data + position, size));
                commands.CopyBufferRegion(core.Native!, (ulong)offset, staging.Page.Resource, (ulong)(staging.Offset + position), (ulong)size);
                position += size;
            }
            Device.Staging.Recorded(staging, Device.CurrentFence);
        }

        private void CopyBuffer(BufferCore from, BufferCore to)
        {
            if (from.Size != to.Size || from.Kind == BufferKind.Readback || to.Kind is not (BufferKind.Readback or BufferKind.Unordered))
            {
                throw new NotSupportedException($"A {from.Kind} buffer of {from.Size} bytes cannot be copied to a {to.Kind} buffer of {to.Size}.");
            }
            D12.ID3D12Resource source;
            long offset;
            if (from.Kind == BufferKind.Constant)
            {
                var staging = Device.Staging.Allocate(from.Size);
                NativeMemory.Copy(from.Shadow, staging.Data, (nuint)from.Size);
                Device.Staging.Recorded(staging, Device.CurrentFence);
                source = staging.Page.Resource;
                offset = staging.Offset;
            }
            else
            {
                source = from.CopySource(out offset);
                if (from.Kind == BufferKind.Unordered)
                {
                    Use(from);
                    States.Require(from, D12.ResourceStates.CopySource);
                }
            }
            if (to.Kind == BufferKind.Unordered)
            {
                Use(to);
                States.Require(to, D12.ResourceStates.CopyDest);
            }
            States.Flush();
            commands.CopyBufferRegion(to.Native!, 0, source, (ulong)offset, (ulong)from.Filled);
            to.WrittenIn = Device.CurrentFence;
        }

        public void ResolveSubresource(Resource source, int sourceSubresource, Resource destination, int destinationSubresource, Format format)
        {
            var from = (TextureCore)source.Core;
            var to = (TextureCore)destination.Core;
            Resolve(from, sourceSubresource, to, destinationSubresource, format);
        }

        internal void Resolve(TextureCore from, int sourceSubresource, TextureCore to, int destinationSubresource, Format format)
        {
            States.Require(from, RangeOf(from, sourceSubresource), D12.ResourceStates.ResolveSource);
            States.Require(to, RangeOf(to, destinationSubresource), D12.ResourceStates.ResolveDest);
            States.Flush();
            commands.ResolveSubresource(to.Native!, (uint)destinationSubresource, from.Native!, (uint)sourceSubresource, Formats.Native(format));
        }

        private static SubresourceRange RangeOf(TextureCore texture, int subresource)
        {
            var mips = texture.Description.MipLevels;
            if ((uint)subresource >= (uint)(mips * texture.Description.ArraySize))
            {
                throw new ArgumentOutOfRangeException(nameof(subresource));
            }
            return new SubresourceRange(subresource % mips, 1, subresource / mips, 1, 0, 1);
        }

        // ---- maps and updates ----

        /// <summary>
        /// WriteDiscard hands out new memory every time, so each draw keeps the data it was recorded with. Read waits for
        /// the GPU to finish the copy into the staging resource.
        /// </summary>
        public DataBox MapSubresource(Resource? resource, int subresource, MapMode mode, MapFlags flags)
        {
            ArgumentNullException.ThrowIfNull(resource);
            ObjectDisposedException.ThrowIf(resource.IsDisposed, resource);
            if (mode == MapMode.WriteDiscard)
            {
                if (resource.Core is not BufferCore { Kind: BufferKind.Constant or BufferKind.Dynamic } buffer)
                {
                    throw new ArgumentException("Only dynamic buffers can be mapped for writing.");
                }
                if (buffer.Kind == BufferKind.Constant)
                {
                    return new DataBox((IntPtr)buffer.Shadow, buffer.Size, buffer.Size);
                }
                return Discard(buffer, buffer.Size);
            }
            switch (resource.Core)
            {
                case BufferCore { Kind: BufferKind.Readback } buffer:
                    WaitForCopy(buffer.WrittenIn);
                    return new DataBox((IntPtr)buffer.Mapped, buffer.Size, buffer.Size);
                case TextureCore { IsReadback: true } texture:
                    WaitForCopy(texture.WrittenIn);
                    var footprint = texture.Footprints![subresource];
                    var pitch = (int)footprint.Footprint.RowPitch;
                    return new DataBox((IntPtr)(texture.Mapped + footprint.Offset), pitch, pitch * (int)texture.RowCounts![subresource]);
                default:
                    throw new ArgumentException("Only staging resources can be mapped for reading.");
            }
        }

        public DataBox MapSubresource(Buffer resource, MapMode mode, MapFlags flags, out DataStream stream)
        {
            var box = MapSubresource(resource, 0, mode, flags);
            stream = new DataStream(box.DataPointer, resource.Description.SizeInBytes, true, mode != MapMode.Read);
            return box;
        }

        /// <summary>
        /// Maps a dynamic structured buffer for writing its first bytes only; the rest reads as zeros until the next map.
        /// Every discard takes new memory, so a large buffer that is mostly empty should say how much it needs.
        /// </summary>
        public DataBox MapDiscard(Buffer resource, int sizeInBytes)
        {
            ObjectDisposedException.ThrowIf(resource.IsDisposed, resource);
            if (resource.Core is not BufferCore { Kind: BufferKind.Dynamic, Stride: > 0 } buffer)
            {
                throw new ArgumentException("Only dynamic structured buffers can be mapped in part.");
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(sizeInBytes, buffer.Stride);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(sizeInBytes, buffer.Size);
            return Discard(buffer, sizeInBytes);
        }

        private DataBox Discard(BufferCore buffer, int size)
        {
            Rename(buffer, size);
            return new DataBox((IntPtr)(buffer.Range.Block.Data + buffer.Range.Offset), size, size);
        }

        public void UnmapSubresource(Resource? resource, int subresource)
        {
            if (resource?.Core is BufferCore { Kind: BufferKind.Constant } buffer)
            {
                ConstantsWritten(buffer);
            }
        }

        private void WaitForCopy(ulong submission)
        {
            if (submission == Device.CurrentFence)
            {
                Submit();
            }
            Device.WaitFor(submission);
        }

        private void Rename(BufferCore buffer, int size)
        {
            buffer.Rename(size);
            if (buffer.Bindings > 0)
            {
                Changed |= Changes.Vertices | Changes.Indices;
            }
            if (buffer.ShaderBindings > 0)
            {
                VertexShader.ResourcesChanged = uint.MaxValue;
                PixelShader.ResourcesChanged = uint.MaxValue;
                ComputeShader.ResourcesChanged = uint.MaxValue;
            }
        }

        public void UpdateSubresource<T>(ref T data, Resource resource, int subresource = 0, int rowPitch = 0, int depthPitch = 0) where T : struct
        {
            fixed (byte* source = &Unsafe.As<T, byte>(ref data))
            {
                Update(new DataBox((IntPtr)source, rowPitch, depthPitch), resource, subresource, Unsafe.SizeOf<T>());
            }
        }

        public void UpdateSubresource<T>(T[] data, Resource resource, int subresource = 0, int rowPitch = 0, int depthPitch = 0) where T : struct
        {
            fixed (byte* source = &Unsafe.As<T, byte>(ref data[0]))
            {
                Update(new DataBox((IntPtr)source, rowPitch, depthPitch), resource, subresource, (long)data.Length * Unsafe.SizeOf<T>());
            }
        }

        public void UpdateSubresource(DataBox source, Resource resource, int subresource = 0)
        {
            Update(source, resource, subresource, long.MaxValue);
        }

        private void Update(in DataBox source, Resource resource, int subresource, long available)
        {
            ObjectDisposedException.ThrowIf(resource.IsDisposed, resource);
            if (resource.Core is BufferCore buffer)
            {
                if (available < buffer.Size)
                {
                    throw new ArgumentException($"The buffer holds {buffer.Size} bytes, but only {available} were given.");
                }
                switch (buffer.Kind)
                {
                    case BufferKind.Constant:
                        NativeMemory.Copy((void*)source.DataPointer, buffer.Shadow, (nuint)buffer.Size);
                        ConstantsWritten(buffer);
                        break;
                    case BufferKind.Static:
                        Rename(buffer, buffer.Size);
                        Device.QueueUpload(buffer, (void*)source.DataPointer);
                        break;
                    case BufferKind.Unordered:
                        //in order with the shaders that write it, so not through the uploads, which run ahead of the frame
                        var bytes = Device.Staging.Allocate(buffer.Size);
                        NativeMemory.Copy((void*)source.DataPointer, bytes.Data, (nuint)buffer.Size);
                        Use(buffer);
                        States.Require(buffer, D12.ResourceStates.CopyDest);
                        States.Flush();
                        commands.CopyBufferRegion(buffer.Native!, 0, bytes.Page.Resource, (ulong)bytes.Offset, (ulong)buffer.Size);
                        Device.Staging.Recorded(bytes, Device.CurrentFence);
                        break;
                    default:
                        throw new NotSupportedException($"A {buffer.Kind} buffer cannot be updated.");
                }
                return;
            }
            var texture = (TextureCore)resource.Core;
            var description = texture.Description;
            if (texture.IsReadback || texture.PlaneCount > 1 || description.SampleDescription.Count > 1)
            {
                throw new NotSupportedException("Only textures with one plane and one sample can be updated.");
            }
            var range = RangeOf(texture, subresource);
            var footprints = new D12.PlacedSubresourceFootPrint[1];
            var rows = new uint[1];
            var rowSizes = new ulong[1];
            native.GetCopyableFootprints(texture.Native!.Description, (uint)subresource, 1, 0, footprints, rows, rowSizes, out var total);
            var staging = Device.Staging.Allocate((long)total);
            var pitch = source.RowPitch > 0 ? source.RowPitch : (int)rowSizes[0];
            Device.CopyRows(new DataBox(source.DataPointer, pitch, source.SlicePitch), staging, footprints[0], rows[0], rowSizes[0]);
            var footprint = footprints[0];
            footprint.Offset += (ulong)staging.Offset;
            States.Require(texture, range, D12.ResourceStates.CopyDest);
            States.Flush();
            commands.CopyTextureRegion(new D12.TextureCopyLocation(texture.Native!, (uint)subresource), 0, 0, 0, new D12.TextureCopyLocation(staging.Page.Resource, footprint));
            Device.Staging.Recorded(staging, Device.CurrentFence);
        }

        // ---- queries ----

        public void Begin(Query query)
        {
        }

        public void End(Query query)
        {
            var core = query.Core;
            if (core.Type == QueryType.Timestamp)
            {
                Device.Timestamps.Record(commands, core.Slot);
                if (!endedQueries.Contains(core))
                {
                    endedQueries.Add(core);
                }
            }
            core.EndedIn = Device.CurrentFence;
        }

        /// <returns>False while the GPU has not got that far.</returns>
        public bool GetData<T>(Query query, AsynchronousFlags flags, out T result) where T : struct
        {
            result = default;
            var core = query.Core;
            if (core.EndedIn == 0)
            {
                return false;
            }
            if (core.EndedIn == Device.CurrentFence)
            {
                if ((flags & AsynchronousFlags.DoNotFlush) != 0)
                {
                    return false;
                }
                Submit();
            }
            if (!Device.IsComplete(core.EndedIn))
            {
                return false;
            }
            var size = core.Type == QueryType.Timestamp ? sizeof(ulong) : Unsafe.SizeOf<QueryDataTimestampDisjoint>();
            if (Unsafe.SizeOf<T>() != size)
            {
                throw new ArgumentException($"{typeof(T).Name} does not fit the result of a {core.Type} query.");
            }
            if (core.Type == QueryType.Timestamp)
            {
                Unsafe.As<T, ulong>(ref result) = Device.Timestamps.Read(core.Slot);
            }
            else
            {
                Unsafe.As<T, QueryDataTimestampDisjoint>(ref result) = new QueryDataTimestampDisjoint { Frequency = Device.Timestamps.Frequency };
            }
            return true;
        }

        // ---- presentation ----

        /// <summary>Puts the finished picture into a buffer of the swap chain and sends the frame off.</summary>
        internal void CopyToBackBuffer(TextureCore source, D12.ID3D12Resource backBuffer, Format format)
        {
            var multisampled = source.Description.SampleDescription.Count > 1;
            var target = multisampled ? D12.ResourceStates.ResolveDest : D12.ResourceStates.CopyDest;
            States.Require(source, multisampled ? D12.ResourceStates.ResolveSource : D12.ResourceStates.CopySource);
            States.Flush();
            commands.ResourceBarrierTransition(backBuffer, D12.ResourceStates.Present, target);
            if (multisampled)
            {
                commands.ResolveSubresource(backBuffer, 0, source.Native!, 0, Formats.Native(format));
            }
            else
            {
                commands.CopyResource(backBuffer, source.Native!);
            }
            commands.ResourceBarrierTransition(backBuffer, target, D12.ResourceStates.Present);
        }
    }
}
