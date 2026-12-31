using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;

namespace CodeWalker.Rendering.Direct3D12
{
    public sealed class InputAssemblerStage
    {
        private readonly DeviceContext context;

        internal InputLayoutCore? Layout;
        internal PrimitiveTopology Topology;
        internal BufferCore? Vertices;
        internal int VertexStride;
        internal int VertexOffset;
        internal BufferCore? Indices;
        internal Format IndexFormat;
        internal int IndexOffset;

        internal InputAssemblerStage(DeviceContext context)
        {
            this.context = context;
        }

        public InputLayout? InputLayout
        {
            set
            {
                if (Layout != value?.Core)
                {
                    Layout = value?.Core;
                    context.Changed |= Changes.Pipeline;
                }
            }
        }

        public PrimitiveTopology PrimitiveTopology
        {
            get => Topology;
            set
            {
                if (Topology != value)
                {
                    Topology = value;
                    context.Changed |= Changes.Pipeline | Changes.Topology;
                }
            }
        }

        public void SetVertexBuffers(int slot, VertexBufferBinding vertexBufferBinding)
        {
            if (slot != 0)
            {
                throw new NotSupportedException("Vertices come from one buffer, in slot 0.");
            }
            var core = vertexBufferBinding.Buffer is { IsDisposed: false } buffer ? buffer.BufferCore : null;
            if (Vertices == core && VertexStride == vertexBufferBinding.Stride && VertexOffset == vertexBufferBinding.Offset)
            {
                return;
            }
            Swap(ref Vertices, core);
            VertexStride = vertexBufferBinding.Stride;
            VertexOffset = vertexBufferBinding.Offset;
            context.Changed |= Changes.Vertices;
        }

        public void SetIndexBuffer(Buffer? indexBuffer, Format format, int offset)
        {
            var core = indexBuffer is { IsDisposed: false } ? indexBuffer.BufferCore : null;
            if (Indices == core && IndexFormat == format && IndexOffset == offset)
            {
                return;
            }
            if (core != null && format is not (Format.R16_UInt or Format.R32_UInt))
            {
                throw new ArgumentException($"{format} is not an index format.");
            }
            Swap(ref Indices, core);
            IndexFormat = format;
            IndexOffset = offset;
            context.Changed |= Changes.Indices | (Topology is PrimitiveTopology.LineStrip or PrimitiveTopology.TriangleStrip ? Changes.Pipeline : 0);
        }

        private static void Swap(ref BufferCore? slot, BufferCore? value)
        {
            if (value is { Kind: BufferKind.Constant or BufferKind.Readback })
            {
                throw new ArgumentException("The buffer was not created for vertices or indices.");
            }
            if (slot != null)
            {
                slot.Bindings--;
            }
            if (value != null)
            {
                value.Bindings++;
            }
            slot = value;
        }

        internal void Clear()
        {
            InputLayout = null;
            PrimitiveTopology = PrimitiveTopology.Undefined;
            SetVertexBuffers(0, default);
            SetIndexBuffer(null, Format.Unknown, 0);
        }
    }

    public sealed class RasterizerStage
    {
        private const int MaximumViewports = 16;

        private readonly DeviceContext context;
        private readonly RawViewportF[] viewports = new RawViewportF[MaximumViewports];

        internal RasterizerCore? Current;
        internal int ViewportCount;

        internal ref readonly RawViewportF Viewport => ref viewports[0];

        internal RasterizerStage(DeviceContext context)
        {
            this.context = context;
        }

        /// <summary>Reading it returns an object of its own that the caller disposes, as in Direct3D 11.</summary>
        public RasterizerState? State
        {
            get => Current == null ? null : new RasterizerState(context.Device, Current);
            set
            {
                if (Current != value?.Core)
                {
                    Current = value?.Core;
                    context.Changed |= Changes.Pipeline;
                }
            }
        }

        public void SetViewport(float x, float y, float width, float height, float minZ = 0.0f, float maxZ = 1.0f)
        {
            SetViewport(new RawViewportF { X = x, Y = y, Width = width, Height = height, MinDepth = minZ, MaxDepth = maxZ });
        }

        public void SetViewport(RawViewportF viewport)
        {
            viewports[0] = viewport;
            ViewportCount = 1;
            context.Changed |= Changes.Viewport;
        }

        /// <summary>All of them are remembered, but without geometry shaders only the first has an effect.</summary>
        public void SetViewports(RawViewportF[]? viewports, int count = 0)
        {
            var source = viewports.AsSpan(0, count > 0 ? count : viewports?.Length ?? 0);
            source.CopyTo(this.viewports);
            ViewportCount = source.Length;
            context.Changed |= Changes.Viewport;
        }

        public T[] GetViewports<T>() where T : struct
        {
            var result = new T[ViewportCount];
            GetViewports(result);
            return result;
        }

        /// <summary>Fills what is not set with zeros, as in Direct3D 11.</summary>
        public void GetViewports<T>(T[] viewports) where T : struct
        {
            if (Unsafe.SizeOf<T>() != Unsafe.SizeOf<RawViewportF>())
            {
                throw new ArgumentException($"{typeof(T).Name} is not a viewport.");
            }
            var target = MemoryMarshal.Cast<T, RawViewportF>(viewports);
            target.Clear();
            this.viewports.AsSpan(0, Math.Min(ViewportCount, target.Length)).CopyTo(target);
        }

        internal void Clear()
        {
            State = null;
            Array.Clear(viewports);
            ViewportCount = 0;
            context.Changed |= Changes.Viewport;
        }
    }

    public sealed class OutputMergerStage
    {
        public const int SimultaneousRenderTargetCount = 8;

        private readonly DeviceContext context;

        internal readonly RenderTargetViewCore?[] Targets = new RenderTargetViewCore?[SimultaneousRenderTargetCount];
        internal int TargetCount;
        internal DepthStencilViewCore? Depth;
        internal BlendCore? Blend;
        internal DepthStencilCore? DepthStencil;
        internal RawColor4 Factor = new(1, 1, 1, 1);
        internal uint SampleMask = uint.MaxValue;
        internal int StencilReference;

        internal OutputMergerStage(DeviceContext context)
        {
            this.context = context;
        }

        /// <summary>Reading it returns an object of its own that the caller disposes, as in Direct3D 11.</summary>
        public BlendState? BlendState
        {
            get => Blend == null ? null : new BlendState(context.Device, Blend);
            set => SetBlendState(value);
        }

        public DepthStencilState? DepthStencilState
        {
            get => DepthStencil == null ? null : new DepthStencilState(context.Device, DepthStencil);
            set => SetDepthStencilState(value);
        }

        public void SetBlendState(BlendState? blendState, RawColor4? blendFactor, uint sampleMask)
        {
            SetBlendState(blendState, blendFactor, unchecked((int)sampleMask));
        }

        public void SetBlendState(BlendState? blendState, RawColor4? blendFactor = null, int sampleMask = -1)
        {
            var mask = unchecked((uint)sampleMask);
            if (Blend != blendState?.Core || SampleMask != mask)
            {
                Blend = blendState?.Core;
                SampleMask = mask;
                context.Changed |= Changes.Pipeline;
            }
            var factor = blendFactor ?? new RawColor4(1, 1, 1, 1);
            if (factor.R != Factor.R || factor.G != Factor.G || factor.B != Factor.B || factor.A != Factor.A)
            {
                Factor = factor;
                context.Changed |= Changes.BlendFactor;
            }
        }

        public void SetDepthStencilState(DepthStencilState? depthStencilState, int stencilRef = 0)
        {
            if (DepthStencil != depthStencilState?.Core)
            {
                DepthStencil = depthStencilState?.Core;
                context.Changed |= Changes.Pipeline;
            }
            if (StencilReference != stencilRef)
            {
                StencilReference = stencilRef;
                context.Changed |= Changes.StencilReference;
            }
        }

        public void SetRenderTargets(RenderTargetView? renderTargetView)
        {
            SetRenderTargets(null, renderTargetView);
        }

        public void SetRenderTargets(DepthStencilView? depthStencilView, RenderTargetView? renderTargetView)
        {
            Set(depthStencilView, new ReadOnlySpan<RenderTargetView?>(in renderTargetView));
        }

        public void SetRenderTargets(DepthStencilView? depthStencilView, params RenderTargetView?[]? renderTargetViews)
        {
            Set(depthStencilView, renderTargetViews);
        }

        private void Set(DepthStencilView? depthStencilView, ReadOnlySpan<RenderTargetView?> views)
        {
            var depth = depthStencilView is { IsDisposed: false } ? depthStencilView.ViewCore : null;
            var count = 0;
            var same = Depth == depth;
            for (var i = 0; i < Targets.Length; i++)
            {
                var core = i < views.Length && views[i] is { IsDisposed: false } view ? view.ViewCore : null;
                if (core != null)
                {
                    count = i + 1;
                }
                same &= Targets[i] == core;
            }
            if (same)
            {
                return;
            }
            for (var i = 0; i < Targets.Length; i++)
            {
                SetTarget(i, i < count && views[i] is { IsDisposed: false } view ? view.ViewCore : null);
            }
            TargetCount = count;
            SetDepth(depth);
            // Direct3D 11 takes a target away from the shaders that still read it.
            for (var i = 0; i < count; i++)
            {
                if (Targets[i] is { } target)
                {
                    context.UnbindFromShaders(target);
                    context.UnbindUnordered(target.Resource);
                }
            }
            if (depth != null)
            {
                context.UnbindFromShaders(depth);
            }
            context.Changed |= Changes.Targets | Changes.Pipeline;
        }

        private void SetTarget(int slot, RenderTargetViewCore? core)
        {
            if (Targets[slot] is { } old)
            {
                old.Bindings--;
                old.Resource.OutputBindings--;
            }
            if (core != null)
            {
                core.Bindings++;
                core.Resource.OutputBindings++;
            }
            Targets[slot] = core;
        }

        private void SetDepth(DepthStencilViewCore? core)
        {
            if (Depth != null)
            {
                Depth.Bindings--;
                Depth.Resource.OutputBindings--;
            }
            if (core != null)
            {
                core.Bindings++;
                core.Resource.OutputBindings++;
            }
            Depth = core;
        }

        /// <summary>Removes a target that a compute shader is about to write.</summary>
        internal void Unbind(UnorderedAccessViewCore view)
        {
            for (var i = 0; i < TargetCount; i++)
            {
                if (Targets[i]?.Resource == view.Resource)
                {
                    SetTarget(i, null);
                    context.Changed |= Changes.Targets | Changes.Pipeline;
                }
            }
        }

        public void GetRenderTargets(out DepthStencilView? depthStencilView)
        {
            depthStencilView = null;
            if (Depth != null)
            {
                Depth.AddReference();
                depthStencilView = new DepthStencilView(Depth);
            }
        }

        /// <summary>The caller disposes what it gets, as in Direct3D 11. Slots without a target are null.</summary>
        public RenderTargetView[] GetRenderTargets(int numViews)
        {
            var views = new RenderTargetView[numViews];
            for (var i = 0; i < Math.Min(numViews, Targets.Length); i++)
            {
                if (Targets[i] is { } core)
                {
                    core.AddReference();
                    views[i] = new RenderTargetView(core);
                }
            }
            return views;
        }

        public RenderTargetView[] GetRenderTargets(int numViews, out DepthStencilView? depthStencilView)
        {
            GetRenderTargets(out depthStencilView);
            return GetRenderTargets(numViews);
        }

        internal void Clear()
        {
            SetBlendState(null);
            SetDepthStencilState(null);
            Set(null, default);
        }
    }
}
