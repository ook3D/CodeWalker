using System;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>What is bound to one shader stage, and what of it the command list does not know yet.</summary>
    public abstract class CommonShaderStage
    {
        private protected readonly DeviceContext Context;
        internal readonly ShaderKind Kind;

        internal ShaderCore? Current;
        internal readonly BufferCore?[] Constants;
        internal readonly ShaderResourceViewCore?[] Resources;
        internal readonly SamplerCore?[] Samplers = new SamplerCore?[RootLayout.Samplers];

        internal uint ConstantsChanged = uint.MaxValue;
        internal uint ResourcesChanged = uint.MaxValue;
        internal bool SamplersChanged = true;

        /// <summary>Addresses in the root signature of the open command list.</summary>
        internal readonly ulong[] ConstantAddresses;

        /// <summary>The descriptors in the current table, by content.</summary>
        internal readonly ulong[] TableIds;
        internal uint TableSlots;
        internal ShaderCore? TableShader;

        private protected CommonShaderStage(DeviceContext context, ShaderKind kind)
        {
            Context = context;
            Kind = kind;
            Constants = new BufferCore?[RootLayout.Constants(kind)];
            Resources = new ShaderResourceViewCore?[RootLayout.Resources(kind)];
            ConstantAddresses = new ulong[Constants.Length];
            TableIds = new ulong[Resources.Length];
        }

        private protected void SetShader(ShaderCore? shader)
        {
            if (Current != shader)
            {
                Current = shader;
                Context.ShaderChanged(this);
            }
        }

        public void SetConstantBuffer(int slot, Buffer? constantBuffer)
        {
            var core = constantBuffer is { IsDisposed: false } ? constantBuffer.BufferCore : null;
            Check(slot, Constants.Length, "constant buffer");
            var old = Constants[slot];
            if (old == core)
            {
                return;
            }
            if (core is { Kind: not BufferKind.Constant })
            {
                throw new ArgumentException("The buffer was not created as a constant buffer.");
            }
            var bit = 1u << slot;
            if (old != null)
            {
                old.BoundSlots[(int)Kind] &= ~bit;
                old.Bindings--;
            }
            if (core != null)
            {
                core.BoundSlots[(int)Kind] |= bit;
                core.Bindings++;
            }
            Constants[slot] = core;
            ConstantsChanged |= bit;
        }

        public void SetShaderResource(int slot, ShaderResourceView? resourceView)
        {
            var core = resourceView is { IsDisposed: false } ? resourceView.ViewCore : null;
            Check(slot, Resources.Length, "shader resource");
            // Reading what is being written gives nothing, as in Direct3D 11.
            if (core != null && core.Resource.OutputBindings > 0 && Context.IsWrittenByOutput(core))
            {
                core = null;
            }
            SetResource(slot, core);
        }

        internal void SetResource(int slot, ShaderResourceViewCore? core)
        {
            var old = Resources[slot];
            if (old == core)
            {
                return;
            }
            if (old != null)
            {
                old.Bindings--;
                old.Resource.ShaderBindings--;
            }
            if (core != null)
            {
                core.Bindings++;
                core.Resource.ShaderBindings++;
            }
            Resources[slot] = core;
            ResourcesChanged |= 1u << slot;
        }

        public void SetShaderResources(int startSlot, params ReadOnlySpan<ShaderResourceView?> resourceViews)
        {
            for (var i = 0; i < resourceViews.Length; i++)
            {
                SetShaderResource(startSlot + i, resourceViews[i]);
            }
        }

        public void SetShaderResources(int startSlot, int count, ShaderResourceView?[] resourceViews)
        {
            SetShaderResources(startSlot, resourceViews.AsSpan(0, count));
        }

        public void SetSampler(int slot, SamplerState? sampler)
        {
            Check(slot, Samplers.Length, "sampler");
            var core = sampler?.Core;
            if (Samplers[slot] != core)
            {
                Samplers[slot] = core;
                SamplersChanged = true;
            }
        }

        public void SetSamplers(int startSlot, params ReadOnlySpan<SamplerState?> samplers)
        {
            for (var i = 0; i < samplers.Length; i++)
            {
                SetSampler(startSlot + i, samplers[i]);
            }
        }

        private void Check(int slot, int limit, string what)
        {
            if ((uint)slot >= (uint)limit)
            {
                throw new ArgumentOutOfRangeException(nameof(slot), $"{Kind} shaders have {limit} {what} slots here, see RootLayout.");
            }
        }

        /// <summary>A new command list knows nothing.</summary>
        internal void Invalidate()
        {
            ConstantsChanged = uint.MaxValue;
            ResourcesChanged = uint.MaxValue;
            SamplersChanged = true;
            Array.Clear(ConstantAddresses);
            TableSlots = 0;
            TableShader = null;
        }

        internal virtual void Clear()
        {
            SetShader(null);
            for (var i = 0; i < Constants.Length; i++)
            {
                SetConstantBuffer(i, null);
            }
            for (var i = 0; i < Resources.Length; i++)
            {
                SetResource(i, null);
            }
            Array.Clear(Samplers);
            SamplersChanged = true;
        }
    }

    public sealed class VertexShaderStage : CommonShaderStage
    {
        internal VertexShaderStage(DeviceContext context) : base(context, ShaderKind.Vertex)
        {
        }

        public void Set(VertexShader? shader)
        {
            SetShader(shader?.Core);
        }
    }

    public sealed class PixelShaderStage : CommonShaderStage
    {
        internal PixelShaderStage(DeviceContext context) : base(context, ShaderKind.Pixel)
        {
        }

        public void Set(PixelShader? shader)
        {
            SetShader(shader?.Core);
        }
    }

    public sealed class ComputeShaderStage : CommonShaderStage
    {
        internal readonly UnorderedAccessViewCore?[] Unordered = new UnorderedAccessViewCore?[RootLayout.ComputeUnordered];

        internal ComputeShaderStage(DeviceContext context) : base(context, ShaderKind.Compute)
        {
        }

        public void Set(ComputeShader? shader)
        {
            SetShader(shader?.Core);
        }

        public void SetUnorderedAccessView(int startSlot, UnorderedAccessView? unorderedAccessView)
        {
            if ((uint)startSlot >= (uint)Unordered.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(startSlot), $"Compute shaders have {Unordered.Length} unordered access slots here, see RootLayout.");
            }
            var core = unorderedAccessView is { IsDisposed: false } ? unorderedAccessView.ViewCore : null;
            var old = Unordered[startSlot];
            if (old == core)
            {
                return;
            }
            if (old != null)
            {
                old.Bindings--;
                old.Resource.OutputBindings--;
            }
            Unordered[startSlot] = core;
            if (core != null)
            {
                core.Bindings++;
                core.Resource.OutputBindings++;
                Context.OutputMerger.Unbind(core);
                Context.UnbindFromShaders(core);
            }
        }

        internal override void Clear()
        {
            base.Clear();
            for (var i = 0; i < Unordered.Length; i++)
            {
                SetUnorderedAccessView(i, null);
            }
        }
    }
}
