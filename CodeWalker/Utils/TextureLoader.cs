using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using SharpDX.WIC;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace CodeWalker.Utils
{
    public class TextureLoader
    {
        /// <summary>
        /// Loads a bitmap using WIC.
        /// </summary>
        /// <param name="factory"></param>
        /// <param name="stream"></param>
        /// <returns></returns>
        public static BitmapSource LoadBitmap(ImagingFactory2 factory, Stream stream)
        {
            using var bitmapDecoder = new BitmapDecoder(
                factory,
                stream,
                DecodeOptions.CacheOnDemand
                );

            using var formatConverter = new FormatConverter(factory);
            using var frame = bitmapDecoder.GetFrame(0);

            formatConverter.Initialize(
                frame,
                PixelFormat.Format32bppPRGBA,
                BitmapDitherType.None,
                null,
                0.0,
                BitmapPaletteType.Custom);

            return new Bitmap(factory, formatConverter, BitmapCreateCacheOption.CacheOnLoad);
        }

        /// <summary>
        /// Creates a <see cref="CodeWalker.Rendering.Direct3D12.Texture2D"/> from a WIC <see cref="SharpDX.WIC.BitmapSource"/>
        /// </summary>
        /// <param name="device">The Direct3D 12 device</param>
        /// <param name="bitmapSource">The WIC bitmap source</param>
        /// <returns>A Texture2D</returns>
        public static CodeWalker.Rendering.Direct3D12.Texture2D CreateTexture2DFromBitmap(Device device, SharpDX.WIC.BitmapSource bitmapSource)
        {
            // Allocate DataStream to receive the WIC image pixels
            int stride = bitmapSource.Size.Width * 4;
            using (var buffer = new SharpDX.DataStream(bitmapSource.Size.Height * stride, true, true))
            {
                // Copy the content of the WIC to the buffer
                bitmapSource.CopyPixels(stride, buffer);
                return new Texture2D(device, new Texture2DDescription()
                {
                    Width = bitmapSource.Size.Width,
                    Height = bitmapSource.Size.Height,
                    ArraySize = 1,
                    BindFlags = BindFlags.ShaderResource,
                    Usage = ResourceUsage.Immutable,
                    CpuAccessFlags = CpuAccessFlags.None,
                    Format = CodeWalker.Rendering.Direct3D12.Format.R8G8B8A8_UNorm,
                    MipLevels = 1,
                    OptionFlags = ResourceOptionFlags.None,
                    SampleDescription = new CodeWalker.Rendering.Direct3D12.SampleDescription(1, 0),
                }, new SharpDX.DataRectangle(buffer.DataPointer, stride));
            }
        }
    }
}
