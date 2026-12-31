using System;
using SharpDX.Direct3D;
using SharpDX.Mathematics.Interop;

namespace CodeWalker.Rendering.Direct3D12
{
    public struct SampleDescription(int count, int quality)
    {
        public int Count = count;
        public int Quality = quality;
    }

    public struct BufferDescription
    {
        public int SizeInBytes;
        public ResourceUsage Usage;
        public BindFlags BindFlags;
        public CpuAccessFlags CpuAccessFlags;
        public ResourceOptionFlags OptionFlags;
        public int StructureByteStride;

        public BufferDescription(int sizeInBytes, ResourceUsage usage, BindFlags bindFlags, CpuAccessFlags cpuAccessFlags, ResourceOptionFlags optionFlags, int structureByteStride)
        {
            SizeInBytes = sizeInBytes;
            Usage = usage;
            BindFlags = bindFlags;
            CpuAccessFlags = cpuAccessFlags;
            OptionFlags = optionFlags;
            StructureByteStride = structureByteStride;
        }
    }

    public struct Texture2DDescription
    {
        public int Width;
        public int Height;
        public int MipLevels;
        public int ArraySize;
        public Format Format;
        public SampleDescription SampleDescription;
        public ResourceUsage Usage;
        public BindFlags BindFlags;
        public CpuAccessFlags CpuAccessFlags;
        public ResourceOptionFlags OptionFlags;

        /// <summary>
        /// Depth value this target is usually cleared to. Direct3D 12 only clears fast when the value is known at
        /// creation. The default fits the reversed depth used by the scene; shadow maps clear to 1.
        /// </summary>
        public float OptimizedClearDepth;
    }

    public struct ShaderResourceViewDescription
    {
        public Format Format;
        public ShaderResourceViewDimension Dimension;
        public BufferResource Buffer;
        public Texture2DResource Texture2D;
        public Texture2DArrayResource Texture2DArray;
        public TextureCubeResource TextureCube;

        public struct BufferResource
        {
            public int FirstElement;
            public int ElementCount;

            // Direct3D 11 declares these as unions with the two fields above.
            public int ElementOffset { readonly get => FirstElement; set => FirstElement = value; }
            public int ElementWidth { readonly get => ElementCount; set => ElementCount = value; }
        }

        public struct Texture2DResource
        {
            public int MostDetailedMip;
            public int MipLevels;
        }

        public struct Texture2DArrayResource
        {
            public int MostDetailedMip;
            public int MipLevels;
            public int FirstArraySlice;
            public int ArraySize;
        }

        public struct TextureCubeResource
        {
            public int MostDetailedMip;
            public int MipLevels;
        }
    }

    public struct RenderTargetViewDescription
    {
        public Format Format;
        public RenderTargetViewDimension Dimension;
        public Texture2DResource Texture2D;
        public Texture2DArrayResource Texture2DArray;

        public struct Texture2DResource
        {
            public int MipSlice;
        }

        public struct Texture2DArrayResource
        {
            public int MipSlice;
            public int FirstArraySlice;
            public int ArraySize;
        }
    }

    public struct DepthStencilViewDescription
    {
        public Format Format;
        public DepthStencilViewDimension Dimension;
        public DepthStencilViewFlags Flags;
        public Texture2DResource Texture2D;
        public Texture2DArrayResource Texture2DArray;

        public struct Texture2DResource
        {
            public int MipSlice;
        }

        public struct Texture2DArrayResource
        {
            public int MipSlice;
            public int FirstArraySlice;
            public int ArraySize;
        }
    }

    public struct UnorderedAccessViewDescription
    {
        public Format Format;
        public UnorderedAccessViewDimension Dimension;
        public BufferResource Buffer;
        public Texture2DResource Texture2D;

        public struct BufferResource
        {
            public int FirstElement;
            public int ElementCount;
            public UnorderedAccessViewBufferFlags Flags;
        }

        public struct Texture2DResource
        {
            public int MipSlice;
        }
    }

    public struct SamplerStateDescription
    {
        public Filter Filter;
        public TextureAddressMode AddressU;
        public TextureAddressMode AddressV;
        public TextureAddressMode AddressW;
        public float MipLodBias;
        public int MaximumAnisotropy;
        public Comparison ComparisonFunction;
        public RawColor4 BorderColor;
        public float MinimumLod;
        public float MaximumLod;

        public static SamplerStateDescription Default()
        {
            return new SamplerStateDescription
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                MaximumAnisotropy = 16,
                ComparisonFunction = Comparison.Never,
                MinimumLod = -float.MaxValue,
                MaximumLod = float.MaxValue,
            };
        }
    }

    public struct RenderTargetBlendDescription
    {
        public RawBool IsBlendEnabled;
        public BlendOption SourceBlend;
        public BlendOption DestinationBlend;
        public BlendOperation BlendOperation;
        public BlendOption SourceAlphaBlend;
        public BlendOption DestinationAlphaBlend;
        public BlendOperation AlphaBlendOperation;
        public ColorWriteMaskFlags RenderTargetWriteMask;
    }

    public struct BlendStateDescription
    {
        public RawBool AlphaToCoverageEnable;
        public RawBool IndependentBlendEnable;
        private RenderTargetBlendDescription[]? renderTarget;

        public RenderTargetBlendDescription[] RenderTarget
        {
            get => renderTarget ??= new RenderTargetBlendDescription[8];
            set => renderTarget = value;
        }

        public static BlendStateDescription Default()
        {
            var description = new BlendStateDescription();
            for (var i = 0; i < description.RenderTarget.Length; i++)
            {
                description.RenderTarget[i] = new RenderTargetBlendDescription
                {
                    SourceBlend = BlendOption.One,
                    DestinationBlend = BlendOption.Zero,
                    BlendOperation = BlendOperation.Add,
                    SourceAlphaBlend = BlendOption.One,
                    DestinationAlphaBlend = BlendOption.Zero,
                    AlphaBlendOperation = BlendOperation.Add,
                    RenderTargetWriteMask = ColorWriteMaskFlags.All,
                };
            }
            return description;
        }
    }

    public struct RasterizerStateDescription
    {
        public FillMode FillMode;
        public CullMode CullMode;
        public RawBool IsFrontCounterClockwise;
        public int DepthBias;
        public float DepthBiasClamp;
        public float SlopeScaledDepthBias;
        public RawBool IsDepthClipEnabled;
        public RawBool IsScissorEnabled;
        public RawBool IsMultisampleEnabled;
        public RawBool IsAntialiasedLineEnabled;

        public static RasterizerStateDescription Default()
        {
            return new RasterizerStateDescription
            {
                FillMode = FillMode.Solid,
                CullMode = CullMode.Back,
                IsDepthClipEnabled = true,
            };
        }
    }

    public struct DepthStencilOperationDescription
    {
        public StencilOperation FailOperation;
        public StencilOperation DepthFailOperation;
        public StencilOperation PassOperation;
        public Comparison Comparison;
    }

    public struct DepthStencilStateDescription
    {
        public RawBool IsDepthEnabled;
        public DepthWriteMask DepthWriteMask;
        public Comparison DepthComparison;
        public RawBool IsStencilEnabled;
        public byte StencilReadMask;
        public byte StencilWriteMask;
        public DepthStencilOperationDescription FrontFace;
        public DepthStencilOperationDescription BackFace;

        public static DepthStencilStateDescription Default()
        {
            var face = new DepthStencilOperationDescription
            {
                FailOperation = StencilOperation.Keep,
                DepthFailOperation = StencilOperation.Keep,
                PassOperation = StencilOperation.Keep,
                Comparison = Comparison.Always,
            };
            return new DepthStencilStateDescription
            {
                IsDepthEnabled = true,
                DepthWriteMask = DepthWriteMask.All,
                DepthComparison = Comparison.Less,
                StencilReadMask = 0xFF,
                StencilWriteMask = 0xFF,
                FrontFace = face,
                BackFace = face,
            };
        }
    }

    public struct InputElement
    {
        public const int AppendAligned = -1;

        public string SemanticName;
        public int SemanticIndex;
        public Format Format;
        public int Slot;
        public int AlignedByteOffset;

        public InputElement(string name, int index, Format format, int offset, int slot)
        {
            SemanticName = name;
            SemanticIndex = index;
            Format = format;
            AlignedByteOffset = offset;
            Slot = slot;
        }

        public InputElement(string name, int index, Format format, int slot) : this(name, index, format, AppendAligned, slot)
        {
        }
    }

    public struct VertexBufferBinding(Buffer? buffer, int stride, int offset)
    {
        public Buffer? Buffer { get; set; } = buffer;
        public int Stride { get; set; } = stride;
        public int Offset { get; set; } = offset;
    }

    public struct QueryDescription
    {
        public QueryType Type;
        public QueryFlags Flags;
    }

    public struct QueryDataTimestampDisjoint
    {
        public long Frequency;
        public RawBool Disjoint;
    }

    public sealed record AdapterInformation(string Description, int VendorId, int DeviceId, long DriverVersion, long Luid, bool IsSoftware);

    /// <summary>Bytes of adapter memory this process may use before the system starts paging, and what it uses now.</summary>
    public readonly record struct VideoMemoryInformation(long Budget, long Usage);
}
