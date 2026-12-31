using System;

// The names and the numeric values are the ones the renderer used with Direct3D 11. Direct3D 12 and
// DXGI use the same numbers for all of these, so the layer converts them with a cast.
namespace CodeWalker.Rendering.Direct3D12
{
    public enum Format
    {
        Unknown = 0,
        R32G32B32A32_Typeless = 1,
        R32G32B32A32_Float = 2,
        R32G32B32A32_UInt = 3,
        R32G32B32A32_SInt = 4,
        R32G32B32_Typeless = 5,
        R32G32B32_Float = 6,
        R32G32B32_UInt = 7,
        R32G32B32_SInt = 8,
        R16G16B16A16_Typeless = 9,
        R16G16B16A16_Float = 10,
        R16G16B16A16_UNorm = 11,
        R16G16B16A16_UInt = 12,
        R16G16B16A16_SNorm = 13,
        R16G16B16A16_SInt = 14,
        R32G32_Typeless = 15,
        R32G32_Float = 16,
        R32G32_UInt = 17,
        R32G32_SInt = 18,
        R32G8X24_Typeless = 19,
        D32_Float_S8X24_UInt = 20,
        R32_Float_X8X24_Typeless = 21,
        X32_Typeless_G8X24_UInt = 22,
        R10G10B10A2_Typeless = 23,
        R10G10B10A2_UNorm = 24,
        R10G10B10A2_UInt = 25,
        R11G11B10_Float = 26,
        R8G8B8A8_Typeless = 27,
        R8G8B8A8_UNorm = 28,
        R8G8B8A8_UNorm_SRgb = 29,
        R8G8B8A8_UInt = 30,
        R8G8B8A8_SNorm = 31,
        R8G8B8A8_SInt = 32,
        R16G16_Typeless = 33,
        R16G16_Float = 34,
        R16G16_UNorm = 35,
        R16G16_UInt = 36,
        R16G16_SNorm = 37,
        R16G16_SInt = 38,
        R32_Typeless = 39,
        D32_Float = 40,
        R32_Float = 41,
        R32_UInt = 42,
        R32_SInt = 43,
        R24G8_Typeless = 44,
        D24_UNorm_S8_UInt = 45,
        R24_UNorm_X8_Typeless = 46,
        X24_Typeless_G8_UInt = 47,
        R8G8_Typeless = 48,
        R8G8_UNorm = 49,
        R8G8_UInt = 50,
        R8G8_SNorm = 51,
        R8G8_SInt = 52,
        R16_Typeless = 53,
        R16_Float = 54,
        D16_UNorm = 55,
        R16_UNorm = 56,
        R16_UInt = 57,
        R16_SNorm = 58,
        R16_SInt = 59,
        R8_Typeless = 60,
        R8_UNorm = 61,
        R8_UInt = 62,
        R8_SNorm = 63,
        R8_SInt = 64,
        A8_UNorm = 65,
        R1_UNorm = 66,
        R9G9B9E5_Sharedexp = 67,
        R8G8_B8G8_UNorm = 68,
        G8R8_G8B8_UNorm = 69,
        BC1_Typeless = 70,
        BC1_UNorm = 71,
        BC1_UNorm_SRgb = 72,
        BC2_Typeless = 73,
        BC2_UNorm = 74,
        BC2_UNorm_SRgb = 75,
        BC3_Typeless = 76,
        BC3_UNorm = 77,
        BC3_UNorm_SRgb = 78,
        BC4_Typeless = 79,
        BC4_UNorm = 80,
        BC4_SNorm = 81,
        BC5_Typeless = 82,
        BC5_UNorm = 83,
        BC5_SNorm = 84,
        B5G6R5_UNorm = 85,
        B5G5R5A1_UNorm = 86,
        B8G8R8A8_UNorm = 87,
        B8G8R8X8_UNorm = 88,
        R10G10B10_Xr_Bias_A2_UNorm = 89,
        B8G8R8A8_Typeless = 90,
        B8G8R8A8_UNorm_SRgb = 91,
        B8G8R8X8_Typeless = 92,
        B8G8R8X8_UNorm_SRgb = 93,
        BC6H_Typeless = 94,
        BC6H_Uf16 = 95,
        BC6H_Sf16 = 96,
        BC7_Typeless = 97,
        BC7_UNorm = 98,
        BC7_UNorm_SRgb = 99,
    }

    public enum Filter
    {
        MinMagMipPoint = 0,
        MinMagPointMipLinear = 1,
        MinPointMagLinearMipPoint = 4,
        MinPointMagMipLinear = 5,
        MinLinearMagMipPoint = 16,
        MinLinearMagPointMipLinear = 17,
        MinMagLinearMipPoint = 20,
        MinMagMipLinear = 21,
        Anisotropic = 85,
        ComparisonMinMagMipPoint = 128,
        ComparisonMinMagPointMipLinear = 129,
        ComparisonMinPointMagLinearMipPoint = 132,
        ComparisonMinPointMagMipLinear = 133,
        ComparisonMinLinearMagMipPoint = 144,
        ComparisonMinLinearMagPointMipLinear = 145,
        ComparisonMinMagLinearMipPoint = 148,
        ComparisonMinMagMipLinear = 149,
        ComparisonAnisotropic = 213,
        MinimumMinMagMipPoint = 256,
        MinimumMinMagPointMipLinear = 257,
        MinimumMinPointMagLinearMipPoint = 260,
        MinimumMinPointMagMipLinear = 261,
        MinimumMinLinearMagMipPoint = 272,
        MinimumMinLinearMagPointMipLinear = 273,
        MinimumMinMagLinearMipPoint = 276,
        MinimumMinMagMipLinear = 277,
        MinimumAnisotropic = 341,
        MaximumMinMagMipPoint = 384,
        MaximumMinMagPointMipLinear = 385,
        MaximumMinPointMagLinearMipPoint = 388,
        MaximumMinPointMagMipLinear = 389,
        MaximumMinLinearMagMipPoint = 400,
        MaximumMinLinearMagPointMipLinear = 401,
        MaximumMinMagLinearMipPoint = 404,
        MaximumMinMagMipLinear = 405,
        MaximumAnisotropic = 469,
    }

    public enum TextureAddressMode
    {
        Wrap = 1,
        Mirror = 2,
        Clamp = 3,
        Border = 4,
        MirrorOnce = 5,
    }

    public enum Comparison
    {
        Never = 1,
        Less = 2,
        Equal = 3,
        LessEqual = 4,
        Greater = 5,
        NotEqual = 6,
        GreaterEqual = 7,
        Always = 8,
    }

    public enum BlendOption
    {
        Zero = 1,
        One = 2,
        SourceColor = 3,
        InverseSourceColor = 4,
        SourceAlpha = 5,
        InverseSourceAlpha = 6,
        DestinationAlpha = 7,
        InverseDestinationAlpha = 8,
        DestinationColor = 9,
        InverseDestinationColor = 10,
        SourceAlphaSaturate = 11,
        BlendFactor = 14,
        InverseBlendFactor = 15,
        SecondarySourceColor = 16,
        InverseSecondarySourceColor = 17,
        SecondarySourceAlpha = 18,
        InverseSecondarySourceAlpha = 19,
    }

    public enum BlendOperation
    {
        Add = 1,
        Subtract = 2,
        ReverseSubtract = 3,
        Minimum = 4,
        Maximum = 5,
    }

    [Flags]
    public enum ColorWriteMaskFlags
    {
        Red = 1,
        Green = 2,
        Blue = 4,
        Alpha = 8,
        All = 15,
    }

    public enum StencilOperation
    {
        Keep = 1,
        Zero = 2,
        Replace = 3,
        IncrementAndClamp = 4,
        DecrementAndClamp = 5,
        Invert = 6,
        Increment = 7,
        Decrement = 8,
    }

    public enum CullMode
    {
        None = 1,
        Front = 2,
        Back = 3,
    }

    public enum FillMode
    {
        Wireframe = 2,
        Solid = 3,
    }

    public enum DepthWriteMask
    {
        Zero = 0,
        All = 1,
    }

    [Flags]
    public enum BindFlags
    {
        None = 0,
        VertexBuffer = 1,
        IndexBuffer = 2,
        ConstantBuffer = 4,
        ShaderResource = 8,
        RenderTarget = 32,
        DepthStencil = 64,
        UnorderedAccess = 128,
    }

    [Flags]
    public enum CpuAccessFlags
    {
        None = 0,
        Write = 65536,
        Read = 131072,
    }

    [Flags]
    public enum ResourceOptionFlags
    {
        None = 0,
        TextureCube = 4,
        BufferStructured = 64,
    }

    public enum ResourceUsage
    {
        Default = 0,
        Immutable = 1,
        Dynamic = 2,
        Staging = 3,
    }

    public enum MapMode
    {
        Read = 1,
        WriteDiscard = 4,
    }

    [Flags]
    public enum MapFlags
    {
        None = 0,
    }

    [Flags]
    public enum DepthStencilClearFlags
    {
        Depth = 1,
        Stencil = 2,
    }

    public enum RenderTargetViewDimension
    {
        Unknown = 0,
        Texture2D = 4,
        Texture2DArray = 5,
        Texture2DMultisampled = 6,
    }

    public enum DepthStencilViewDimension
    {
        Unknown = 0,
        Texture2D = 3,
        Texture2DArray = 4,
        Texture2DMultisampled = 5,
    }

    [Flags]
    public enum DepthStencilViewFlags
    {
        None = 0,
        ReadOnlyDepth = 1,
        ReadOnlyStencil = 2,
    }

    public enum UnorderedAccessViewDimension
    {
        Unknown = 0,
        Buffer = 1,
        Texture2D = 4,
    }

    [Flags]
    public enum UnorderedAccessViewBufferFlags
    {
        None = 0,
    }

    public enum QueryType
    {
        Timestamp = 2,
        TimestampDisjoint = 3,
    }

    [Flags]
    public enum QueryFlags
    {
        None = 0,
    }

    [Flags]
    public enum AsynchronousFlags
    {
        None = 0,
        DoNotFlush = 1,
    }

    [Flags]
    public enum DeviceCreationFlags
    {
        None = 0,
        Debug = 2,
    }
}
