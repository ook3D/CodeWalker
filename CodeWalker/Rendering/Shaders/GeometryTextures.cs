using CodeWalker.Rendering.Direct3D12;
using System.Runtime.CompilerServices;

namespace CodeWalker.Rendering
{
    /// <summary>What a shader reads for one geometry: a texture for each pixel shader register, then the vertex shader's tint palette.</summary>
    [InlineArray(Length)]
    internal struct GeometryTextures
    {
        public const int PixelSlots = 16;
        public const int TintPalette = PixelSlots;
        public const int Length = PixelSlots + 1;

        private ShaderResourceView? first;

        /// <summary>Binds the ones that are there. A shader doesn't sample the others.</summary>
        public void Bind(DeviceContext context, int firstSlot = 0, int endSlot = PixelSlots)
        {
            for (int slot = firstSlot; slot < endSlot; slot++)
            {
                if (this[slot] is { } texture)
                {
                    context.PixelShader.SetShaderResource(slot, texture);
                }
            }
            if (this[TintPalette] is { } palette)
            {
                context.VertexShader.SetShaderResource(0, palette);
            }
        }
    }
}
