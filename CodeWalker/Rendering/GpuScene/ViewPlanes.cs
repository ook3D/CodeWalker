using System;
using System.Runtime.CompilerServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;

namespace CodeWalker.Rendering
{
    /// <summary>The four sides of a view and the plane near it, with the camera in the origin. Positive is inside.</summary>
    [InlineArray(Count)]
    internal struct ViewPlanes
    {
        public const int Count = 5;

        private Vector4 first;

        public ViewPlanes(in Matrix m)
        {
            // what the graphics card keeps of a vertex: -w <= x <= w, -w <= y <= w, and z <= w as near is one
            this[0] = Normalize(m.M14 + (double)m.M11, m.M24 + (double)m.M21, m.M34 + (double)m.M31, m.M44 + (double)m.M41);
            this[1] = Normalize(m.M14 - (double)m.M11, m.M24 - (double)m.M21, m.M34 - (double)m.M31, m.M44 - (double)m.M41);
            this[2] = Normalize(m.M14 + (double)m.M12, m.M24 + (double)m.M22, m.M34 + (double)m.M32, m.M44 + (double)m.M42);
            this[3] = Normalize(m.M14 - (double)m.M12, m.M24 - (double)m.M22, m.M34 - (double)m.M32, m.M44 - (double)m.M42);
            this[4] = Normalize(m.M14 - (double)m.M13, m.M24 - (double)m.M23, m.M34 - (double)m.M33, m.M44 - (double)m.M43);
        }

        private static Vector4 Normalize(double x, double y, double z, double w)
        {
            var length = Math.Sqrt((x * x) + (y * y) + (z * z));
            return length > 0 ? new Vector4((float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length)) : Vector4.Zero;
        }

        /// <summary>Whether a box may be in the view. What is not a number is, as in GpuCull.hlsli.</summary>
        public readonly bool IsInView(in LightVolume box)
        {
            for (var i = 0; i < Count; i++)
            {
                var plane = this[i];
                var normal = new Vector3(plane.X, plane.Y, plane.Z);
                var reach = Math.Abs(Vector3.Dot(normal, box.X)) + Math.Abs(Vector3.Dot(normal, box.Y)) + Math.Abs(Vector3.Dot(normal, box.Z));
                if (Vector3.Dot(normal, box.Centre) + plane.W < -reach)
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// The half axes of a box around all that a light reaches. Outside of it the shaders in LightPS.hlsli give nothing at all.
    /// GpuCullLightsCS.hlsl has the same.
    /// </summary>
    internal readonly struct LightVolume
    {
        public readonly Vector3 Centre;
        public readonly Vector3 X;
        public readonly Vector3 Y;
        public readonly Vector3 Z;

        /// <param name="centre">Relative to the camera.</param>
        /// <param name="angleOrLength">Half of the angle of a cone, or half of the length of a capsule.</param>
        public LightVolume(LightType type, Vector3 centre, Vector3 direction, Vector3 tangentX, Vector3 tangentY, float falloff, float angleOrLength)
        {
            var extent = Math.Abs(falloff);
            var margin = 0.01f + (extent * 0.001f) + (centre.Length() * 1e-5f);
            var size = new Vector3(extent + margin);
            if (type == LightType.Spot && angleOrLength >= 0 && Math.Cos(angleOrLength) > 0.01 && IsOne(direction) && IsOne(tangentX) && IsOne(tangentY)
                && IsZero(direction, tangentX) && IsZero(direction, tangentY) && IsZero(tangentX, tangentY))
            {
                var side = (extent * (float)Math.Sin(angleOrLength)) + margin;
                Centre = centre + (direction * (extent * 0.5f));
                X = tangentX * side;
                Y = tangentY * side;
                Z = direction * ((extent * 0.5f) + margin);
                return;
            }
            if (type == LightType.Capsule)
            {
                var length = direction * (angleOrLength * 1.001f);
                size += new Vector3(Math.Abs(length.X), Math.Abs(length.Y), Math.Abs(length.Z));
            }
            Centre = centre;
            X = new Vector3(size.X, 0, 0);
            Y = new Vector3(0, size.Y, 0);
            Z = new Vector3(0, 0, size.Z);
        }

        private static bool IsOne(Vector3 value) => Math.Abs(Vector3.Dot(value, value) - 1) < 0.001f;

        private static bool IsZero(Vector3 a, Vector3 b) => Math.Abs(Vector3.Dot(a, b)) < 0.001f;
    }
}
