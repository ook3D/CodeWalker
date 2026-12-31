using System;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using SixLabors.ImageSharp.PixelFormats;
using System.IO;
using System.Runtime.InteropServices;
using Image = SixLabors.ImageSharp.Image;

namespace CodeWalker.Utils
{
    public static class TextureLoader
    {
        /// <summary>Makes a texture from an image file, with the colours multiplied by alpha.</summary>
        public static Texture2D LoadTexture(Device device, Stream stream)
        {
            var pixels = LoadPixels(stream, out int width, out int height);
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                return new Texture2D(device, new Texture2DDescription()
                {
                    Width = width,
                    Height = height,
                    ArraySize = 1,
                    BindFlags = BindFlags.ShaderResource,
                    Usage = ResourceUsage.Immutable,
                    CpuAccessFlags = CpuAccessFlags.None,
                    Format = Format.R8G8B8A8_UNorm,
                    MipLevels = 1,
                    OptionFlags = ResourceOptionFlags.None,
                    SampleDescription = new SampleDescription(1, 0),
                }, new DataRectangle(handle.AddrOfPinnedObject(), width * 4));
            }
            finally
            {
                handle.Free();
            }
        }

        internal static Rgba32[] LoadPixels(Stream stream, out int width, out int height)
        {
            using var image = Image.Load<Rgba32>(stream);
            width = image.Width;
            height = image.Height;
            var pixels = new Rgba32[width * height];
            image.CopyPixelDataTo(pixels);
            foreach (ref var pixel in pixels.AsSpan())
            {
                pixel.R = Multiply(pixel.R, pixel.A);
                pixel.G = Multiply(pixel.G, pixel.A);
                pixel.B = Multiply(pixel.B, pixel.A);
            }
            return pixels;
        }

        private static byte Multiply(byte colour, byte alpha)
        {
            return (byte)(((colour * alpha) + 127) / 255);
        }
    }
}
