using System;

namespace CodeWalker.Rendering.Direct3D12
{
    public static class FormatHelper
    {
        /// <summary>Size of one pixel. The block compressed formats have none.</summary>
        public static int SizeOfInBytes(Format format)
        {
            return (int)Vortice.DXGI.FormatHelper.GetBitsPerPixel(Formats.Native(format)) / 8;
        }
    }

    internal static class Formats
    {
        public static Vortice.DXGI.Format Native(Format format)
        {
            return (Vortice.DXGI.Format)format;
        }

        public static bool IsDepthStencil(Format format)
        {
            return format is Format.D32_Float_S8X24_UInt or Format.D32_Float or Format.D24_UNorm_S8_UInt or Format.D16_UNorm;
        }

        public static bool HasStencil(Format format)
        {
            return format is Format.D32_Float_S8X24_UInt or Format.D24_UNorm_S8_UInt;
        }

        /// <summary>The depth format of a resource that may have been created without a type.</summary>
        public static Format ToDepth(Format format)
        {
            return format switch
            {
                Format.R32G8X24_Typeless => Format.D32_Float_S8X24_UInt,
                Format.R32_Typeless => Format.D32_Float,
                Format.R24G8_Typeless => Format.D24_UNorm_S8_UInt,
                Format.R16_Typeless => Format.D16_UNorm,
                _ => format,
            };
        }

        /// <summary>Depth and stencil are separate subresources in Direct3D 12.</summary>
        public static int PlaneCount(Format format)
        {
            return format is Format.R32G8X24_Typeless or Format.R24G8_Typeless || HasStencil(format) ? 2 : 1;
        }

        public static int StencilPlane(Format viewFormat)
        {
            return viewFormat is Format.X32_Typeless_G8X24_UInt or Format.X24_Typeless_G8_UInt ? 1 : 0;
        }

        public static bool IsTypeless(Format format)
        {
            return format is Format.R32G32B32A32_Typeless or Format.R32G32B32_Typeless or Format.R16G16B16A16_Typeless or Format.R32G32_Typeless
                or Format.R32G8X24_Typeless or Format.R10G10B10A2_Typeless or Format.R8G8B8A8_Typeless or Format.R16G16_Typeless
                or Format.R32_Typeless or Format.R24G8_Typeless or Format.R8G8_Typeless or Format.R16_Typeless or Format.R8_Typeless
                or Format.BC1_Typeless or Format.BC2_Typeless or Format.BC3_Typeless or Format.BC4_Typeless or Format.BC5_Typeless
                or Format.BC6H_Typeless or Format.BC7_Typeless or Format.B8G8R8A8_Typeless or Format.B8G8R8X8_Typeless;
        }

        /// <summary>A typed format of a colour target, for the operations that cannot take a typeless one.</summary>
        public static Format ToColour(Format format)
        {
            return format switch
            {
                Format.R8G8B8A8_Typeless => Format.R8G8B8A8_UNorm,
                Format.B8G8R8A8_Typeless => Format.B8G8R8A8_UNorm,
                Format.R16G16B16A16_Typeless => Format.R16G16B16A16_Float,
                Format.R32G32B32A32_Typeless => Format.R32G32B32A32_Float,
                _ => format,
            };
        }
    }
}
