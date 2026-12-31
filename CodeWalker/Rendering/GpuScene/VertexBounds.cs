using System;
using System.Runtime.InteropServices;
using SharpDX;

namespace CodeWalker.Rendering
{
    /// <summary>The box around the vertices of a mesh, from the vertices themselves: files can be wrong about theirs.</summary>
    /// <param name="Normal">The length of the longest normal.</param>
    internal sealed record VertexBounds(Vector3 Min, Vector3 Max, float Normal)
    {
        /// <param name="vertices">Each starts with its position and then the normal, either as numbers or packed.</param>
        /// <returns>Null if something is drawn that may be anywhere.</returns>
        public static VertexBounds? Get(ReadOnlySpan<byte> vertices, int stride, ReadOnlySpan<ushort> indices, bool isPacked)
        {
            const int Position = 3 * sizeof(float);
            if (stride < Position + (isPacked ? sizeof(uint) : Position))
            {
                return null;
            }
            var count = vertices.Length / stride;
            var last = 0;
            foreach (var index in indices)
            {
                last = Math.Max(last, index);
            }
            if (last >= count)
            {
                return null; // the graphics card reads zeros there
            }
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var normal = isPacked ? 3f : 0; // the square
            var isNumber = true;
            for (var i = 0; i < count; i++)
            {
                var vertex = vertices[(i * stride)..];
                var position = MemoryMarshal.Read<Vector3>(vertex);
                isNumber &= float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
                if (!isPacked)
                {
                    normal = MathF.Max(normal, MemoryMarshal.Read<Vector3>(vertex[Position..]).LengthSquared()); // keeps what is not a number
                }
            }
            return isNumber ? new VertexBounds(min, max, MathF.Sqrt(normal)) : null;
        }
    }
}
