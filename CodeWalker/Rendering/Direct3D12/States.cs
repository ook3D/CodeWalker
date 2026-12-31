using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using SharpDX.Mathematics.Interop;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// Equal state descriptions share one core with a small number for the pipeline key. They live as long as the
    /// device: there are a few dozen, and a pipeline made from one outlives the object that described it anyway.
    /// </summary>
    internal sealed class Interned<T> where T : class
    {
        private readonly Lock internLock = new();
        private readonly Dictionary<string, T> items = [];

        public T Get(string key, Func<int, T> create)
        {
            lock (internLock)
            {
                if (!items.TryGetValue(key, out var item))
                {
                    // the pipeline key keeps 16 bits, and 0 means nothing is bound
                    if (items.Count >= ushort.MaxValue)
                    {
                        throw new InvalidOperationException($"Too many different {typeof(T).Name} objects.");
                    }
                    item = create(items.Count + 1);
                    items.Add(key, item);
                }
                return item;
            }
        }
    }

    /// <summary>Writes a description down as text: equal text means equal state, in this run and in the next.</summary>
    internal sealed class KeyWriter
    {
        private readonly MemoryStream stream = new();
        private readonly BinaryWriter writer;

        public KeyWriter()
        {
            writer = new BinaryWriter(stream);
        }

        public KeyWriter Add(int value)
        {
            writer.Write(value);
            return this;
        }

        public KeyWriter Add(float value)
        {
            writer.Write(value);
            return this;
        }

        public KeyWriter Add(bool value)
        {
            writer.Write(value);
            return this;
        }

        public KeyWriter Add(string value)
        {
            writer.Write(value);
            return this;
        }

        public override string ToString()
        {
            writer.Flush();
            return Convert.ToHexString(stream.GetBuffer(), 0, (int)stream.Length);
        }
    }

    internal sealed class BlendCore(int id, string key, BlendStateDescription description)
    {
        public readonly int Id = id;
        public readonly string Key = key;
        public readonly BlendStateDescription Description = description;

        /// <param name="writtenTargets">Targets the pixel shader has an output for. Direct3D 12 leaves what ends up in the others undefined.</param>
        public D12.BlendDescription ToNative(uint writtenTargets)
        {
            var native = new D12.BlendDescription { AlphaToCoverageEnable = (bool)Description.AlphaToCoverageEnable, IndependentBlendEnable = true };
            for (var i = 0; i < 8; i++)
            {
                var source = Description.RenderTarget[Description.IndependentBlendEnable ? i : 0];
                var mask = (writtenTargets & (1u << i)) != 0 ? (D12.ColorWriteEnable)source.RenderTargetWriteMask : 0;
                // Direct3D 12 validates the factors of disabled blending too, and the renderer leaves those at zero.
                native.RenderTarget[i] = source.IsBlendEnabled
                    ? new D12.RenderTargetBlendDescription(true, false, (D12.Blend)source.SourceBlend, (D12.Blend)source.DestinationBlend, (D12.BlendOperation)source.BlendOperation,
                        (D12.Blend)source.SourceAlphaBlend, (D12.Blend)source.DestinationAlphaBlend, (D12.BlendOperation)source.AlphaBlendOperation, D12.LogicOp.Noop, mask)
                    : new D12.RenderTargetBlendDescription(false, false, D12.Blend.One, D12.Blend.Zero, D12.BlendOperation.Add,
                        D12.Blend.One, D12.Blend.Zero, D12.BlendOperation.Add, D12.LogicOp.Noop, mask);
            }
            return native;
        }

        public static BlendCore Get(Device device, BlendStateDescription description)
        {
            var writer = new KeyWriter().Add(description.AlphaToCoverageEnable).Add(description.IndependentBlendEnable);
            foreach (var target in description.RenderTarget)
            {
                writer.Add(target.IsBlendEnabled).Add((int)target.SourceBlend).Add((int)target.DestinationBlend).Add((int)target.BlendOperation)
                    .Add((int)target.SourceAlphaBlend).Add((int)target.DestinationAlphaBlend).Add((int)target.AlphaBlendOperation).Add((int)target.RenderTargetWriteMask);
            }
            var key = writer.ToString();
            return device.BlendStates.Get(key, id =>
            {
                // the array is shared with the caller, who may go on to describe the next state in it
                description.RenderTarget = (RenderTargetBlendDescription[])description.RenderTarget.Clone();
                return new BlendCore(id, key, description);
            });
        }
    }

    internal sealed class RasterizerCore(int id, string key, RasterizerStateDescription description)
    {
        public readonly int Id = id;
        public readonly string Key = key;
        public readonly RasterizerStateDescription Description = description;

        public D12.RasterizerDescription ToNative()
        {
            return new D12.RasterizerDescription
            {
                FillMode = (D12.FillMode)Description.FillMode,
                CullMode = (D12.CullMode)Description.CullMode,
                FrontCounterClockwise = (bool)Description.IsFrontCounterClockwise,
                DepthBias = Description.DepthBias,
                DepthBiasClamp = Description.DepthBiasClamp,
                SlopeScaledDepthBias = Description.SlopeScaledDepthBias,
                DepthClipEnable = (bool)Description.IsDepthClipEnabled,
                MultisampleEnable = (bool)Description.IsMultisampleEnabled,
                AntialiasedLineEnable = (bool)Description.IsAntialiasedLineEnabled,
            };
        }

        public static RasterizerCore Get(Device device, RasterizerStateDescription description)
        {
            if (description.IsScissorEnabled)
            {
                throw new NotSupportedException("Scissor rectangles are not supported, because nothing in the renderer uses them.");
            }
            var key = new KeyWriter().Add((int)description.FillMode).Add((int)description.CullMode).Add(description.IsFrontCounterClockwise)
                .Add(description.DepthBias).Add(description.DepthBiasClamp).Add(description.SlopeScaledDepthBias).Add(description.IsDepthClipEnabled)
                .Add(description.IsMultisampleEnabled).Add(description.IsAntialiasedLineEnabled).ToString();
            return device.RasterizerStates.Get(key, id => new RasterizerCore(id, key, description));
        }
    }

    internal sealed class DepthStencilCore(int id, string key, DepthStencilStateDescription description)
    {
        public readonly int Id = id;
        public readonly string Key = key;
        public readonly DepthStencilStateDescription Description = description;

        public D12.DepthStencilDescription ToNative(DepthStencilViewCore? target)
        {
            var native = D12.DepthStencilDescription.None;
            if (target == null)
            {
                return native;
            }
            if (Description.IsDepthEnabled)
            {
                native.DepthEnable = true;
                native.DepthWriteMask = target.ReadOnlyDepth ? D12.DepthWriteMask.Zero : (D12.DepthWriteMask)Description.DepthWriteMask;
                native.DepthFunc = (D12.ComparisonFunction)Description.DepthComparison;
            }
            if (Description.IsStencilEnabled && target.HasStencil)
            {
                native.StencilEnable = true;
                native.StencilReadMask = Description.StencilReadMask;
                native.StencilWriteMask = target.ReadOnlyStencil ? (byte)0 : Description.StencilWriteMask;
                native.FrontFace = ToNative(Description.FrontFace);
                native.BackFace = ToNative(Description.BackFace);
            }
            return native;
        }

        private static D12.DepthStencilOperationDescription ToNative(in DepthStencilOperationDescription face)
        {
            return new D12.DepthStencilOperationDescription((D12.StencilOperation)face.FailOperation, (D12.StencilOperation)face.DepthFailOperation,
                (D12.StencilOperation)face.PassOperation, (D12.ComparisonFunction)face.Comparison);
        }

        public static DepthStencilCore Get(Device device, DepthStencilStateDescription description)
        {
            var writer = new KeyWriter().Add(description.IsDepthEnabled).Add((int)description.DepthWriteMask).Add((int)description.DepthComparison)
                .Add(description.IsStencilEnabled).Add(description.StencilReadMask).Add(description.StencilWriteMask);
            foreach (var face in new[] { description.FrontFace, description.BackFace })
            {
                writer.Add((int)face.FailOperation).Add((int)face.DepthFailOperation).Add((int)face.PassOperation).Add((int)face.Comparison);
            }
            var key = writer.ToString();
            return device.DepthStencilStates.Get(key, id => new DepthStencilCore(id, key, description));
        }
    }

    internal sealed class SamplerCore(int id, D12.SamplerDescription description)
    {
        public readonly int Id = id;
        public readonly D12.SamplerDescription Description = description;

        public static SamplerCore Get(Device device, in SamplerStateDescription description)
        {
            var filter = (D12.Filter)description.Filter;
            var comparing = ((int)filter & 0x180) == 0x80;
            var border = description.BorderColor;
            var colour = new Vortice.Mathematics.Color4(border.R, border.G, border.B, border.A);
            // Direct3D 11 ignores the fields a filter has no use for; Direct3D 12 wants valid values in them.
            var native = new D12.SamplerDescription(filter, (D12.TextureAddressMode)description.AddressU, (D12.TextureAddressMode)description.AddressV,
                (D12.TextureAddressMode)description.AddressW, description.MipLodBias, (uint)Math.Clamp(description.MaximumAnisotropy, 1, 16),
                comparing ? (D12.ComparisonFunction)description.ComparisonFunction : D12.ComparisonFunction.Never, colour, description.MinimumLod, description.MaximumLod);
            var key = new KeyWriter().Add((int)filter).Add((int)native.AddressU).Add((int)native.AddressV).Add((int)native.AddressW).Add(native.MipLODBias)
                .Add((int)native.MaxAnisotropy).Add((int)native.ComparisonFunction).Add(border.R).Add(border.G).Add(border.B).Add(border.A)
                .Add(native.MinLOD).Add(native.MaxLOD).ToString();
            return device.Samplers.Get(key, id => new SamplerCore(id, native));
        }
    }

    internal sealed class InputLayoutCore(int id, string key, D12.InputElementDescription[] elements)
    {
        public readonly int Id = id;
        public readonly string Key = key;
        public readonly D12.InputElementDescription[] Elements = elements;

        /// <param name="slots">More than one for commands that the GPU writes only: nothing else binds more vertex buffers.</param>
        public static InputLayoutCore Get(Device device, InputElement[] elements, int slots = 1)
        {
            var writer = new KeyWriter();
            var native = new D12.InputElementDescription[elements.Length];
            for (var i = 0; i < elements.Length; i++)
            {
                ref var element = ref elements[i];
                if (element.Slot < 0 || element.Slot >= slots)
                {
                    throw new NotSupportedException("Vertices come from one buffer, in slot 0.");
                }
                native[i] = new D12.InputElementDescription(element.SemanticName, (uint)element.SemanticIndex, Formats.Native(element.Format), unchecked((uint)element.AlignedByteOffset), (uint)element.Slot);
                writer.Add(element.SemanticName.ToUpperInvariant()).Add(element.SemanticIndex).Add((int)element.Format).Add(element.AlignedByteOffset);
                if (slots > 1)
                {
                    writer.Add(element.Slot);
                }
            }
            var key = writer.ToString();
            return device.InputLayouts.Get(key, id => new InputLayoutCore(id, key, native));
        }
    }

    public sealed class BlendState : DeviceChild
    {
        internal BlendCore Core { get; }
        public BlendStateDescription Description => Core.Description;

        public BlendState(Device device, BlendStateDescription description) : base(device)
        {
            Core = BlendCore.Get(device, description);
        }

        internal BlendState(Device device, BlendCore core) : base(device)
        {
            Core = core;
        }
    }

    public sealed class RasterizerState : DeviceChild
    {
        internal RasterizerCore Core { get; }
        public RasterizerStateDescription Description => Core.Description;

        public RasterizerState(Device device, RasterizerStateDescription description) : base(device)
        {
            Core = RasterizerCore.Get(device, description);
        }

        internal RasterizerState(Device device, RasterizerCore core) : base(device)
        {
            Core = core;
        }
    }

    public sealed class DepthStencilState : DeviceChild
    {
        internal DepthStencilCore Core { get; }
        public DepthStencilStateDescription Description => Core.Description;

        public DepthStencilState(Device device, DepthStencilStateDescription description) : base(device)
        {
            Core = DepthStencilCore.Get(device, description);
        }

        internal DepthStencilState(Device device, DepthStencilCore core) : base(device)
        {
            Core = core;
        }
    }

    public sealed class SamplerState : DeviceChild
    {
        internal SamplerCore Core { get; }
        public SamplerStateDescription Description { get; }

        public SamplerState(Device device, SamplerStateDescription description) : base(device)
        {
            Core = SamplerCore.Get(device, description);
            Description = description;
        }
    }

    public sealed class InputLayout : DeviceChild
    {
        internal InputLayoutCore Core { get; }

        /// <param name="shaderBytecode">Unused. Direct3D 12 checks the layout against the shader when it creates the pipeline.</param>
        public InputLayout(Device device, byte[] shaderBytecode, InputElement[] elements) : base(device)
        {
            Core = InputLayoutCore.Get(device, elements);
        }
    }
}
