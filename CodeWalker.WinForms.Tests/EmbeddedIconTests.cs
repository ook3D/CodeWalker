using System.Runtime.InteropServices;
using CodeWalker.Utils;
using SharpDX.Direct3D;
using CodeWalker.Rendering.Direct3D12;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class EmbeddedIconTests
{
    [Theory]
    [InlineData("icon_google_marker_64x64.png", 64)]
    [InlineData("icon_glokon_normal_32x32.png", 32)]
    [InlineData("icon_glokon_debug_32x32.png", 32)]
    public void MapIconLoadsTextureFromEmbeddedResource(string filename, int size)
    {
        using var device = new Device(DriverType.Warp, DeviceCreationFlags.None);
        var icon = new MapIcon("Test", filename, size, size, 0, 0, 1);
        var errors = new List<string>();
        try
        {
            icon.LoadTexture(device, errors.Add);
            Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
            Assert.NotNull(icon.Tex);
            Assert.Equal(size, icon.Tex.Description.Width);
            Assert.Equal(size, icon.Tex.Description.Height);
            Assert.NotNull(icon.TexView);
            Assert.Equal(ReadExpected(icon.ResourceName), ReadPixels(device, icon.Tex));
        }
        finally { icon.UnloadTexture(); }
    }

    // through another decoder than the one under test
    private static uint[] ReadExpected(string resourceName)
    {
        using var stream = typeof(MapIcon).Assembly.GetManifestResourceStream(resourceName)!;
        using var bitmap = new System.Drawing.Bitmap(stream);
        var pixels = new uint[bitmap.Width * bitmap.Height];
        var alphas = new HashSet<byte>();
        for (var i = 0; i < pixels.Length; i++)
        {
            var colour = bitmap.GetPixel(i % bitmap.Width, i / bitmap.Width);
            alphas.Add(colour.A);
            pixels[i] = Multiply(colour.R, colour.A) | (Multiply(colour.G, colour.A) << 8) | (Multiply(colour.B, colour.A) << 16) | ((uint)colour.A << 24);
        }
        Assert.Contains((byte)0, alphas);
        Assert.True(alphas.Count > 2, "The icon has no soft edges, so it says nothing about how colours and alpha combine.");
        return pixels;
    }

    private static uint Multiply(byte colour, byte alpha) => (uint)Math.Round(colour * alpha / 255.0);

    private static uint[] ReadPixels(Device device, Texture2D texture)
    {
        var description = texture.Description;
        Assert.Equal(Format.R8G8B8A8_UNorm, description.Format);
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        using var staging = new Texture2D(device, description);
        device.ImmediateContext.CopyResource(texture, staging);
        var box = device.ImmediateContext.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
        var pixels = new int[description.Width * description.Height];
        for (var y = 0; y < description.Height; y++)
        {
            Marshal.Copy(box.DataPointer + y * box.RowPitch, pixels, y * description.Width, description.Width);
        }
        device.ImmediateContext.UnmapSubresource(staging, 0);
        return Array.ConvertAll(pixels, pixel => (uint)pixel);
    }

    [Fact]
    public void ColoursAreMultipliedByAlpha()
    {
        using var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(256, 256);
        for (var i = 0; i < 65536; i++)
        {
            image[i % 256, i / 256] = new((byte)i, (byte)(255 - i), 128, (byte)(i / 256));
        }
        using var file = new MemoryStream();
        // the encoder drops the colour of what is transparent by default
        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, file, new() { TransparentColorMode = SixLabors.ImageSharp.Formats.Png.PngTransparentColorMode.Preserve });
        file.Position = 0;

        var pixels = TextureLoader.LoadPixels(file, out var width, out var height);

        Assert.Equal((256, 256), (width, height));
        Assert.All(pixels.Index(), pixel =>
        {
            var alpha = (byte)(pixel.Index / 256);
            Assert.Equal((Multiply((byte)pixel.Index, alpha), Multiply((byte)(255 - pixel.Index), alpha), Multiply(128, alpha), (uint)alpha),
                ((uint)pixel.Item.R, (uint)pixel.Item.G, (uint)pixel.Item.B, (uint)pixel.Item.A));
        });
    }
}
