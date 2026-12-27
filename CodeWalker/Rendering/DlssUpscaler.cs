using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Device = SharpDX.Direct3D11.Device;

namespace CodeWalker.Rendering
{
    public enum DlssMode
    {
        Off = 0,
        Quality = 1,
        Balanced = 2,
        Performance = 3,
    }

    public struct UpscaleVars
    {
        public Matrix ClipToPrevClip;
        public Vector2 RenderSize;
        public Vector2 Jitter;
    }

    /// <summary>
    /// NVIDIA DLSS Super Resolution for the world view. The scene is rendered at RenderSize with a jittered camera, then
    /// Upscale writes it to Output at the back buffer size, along with a matching depth buffer for the overlays.
    /// Only for use on the render thread, as NGX is not thread safe and uses the immediate context.
    /// </summary>
    public sealed class DlssUpscaler : IDisposable
    {
        private const int Success = 1; //NVSDK_NGX_Result_Success
        private const float CutDistance = 100.0f; //camera movement in one frame that counts as a teleport

        [DllImport("CodeWalker.DLSS.dll", CharSet = CharSet.Unicode)]
        private static extern int DlssInit(IntPtr device, string dataPath);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssGetRenderSize(int quality, int width, int height, out int renderWidth, out int renderHeight);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssCreateFeature(IntPtr context, int quality, int renderWidth, int renderHeight, int width, int height, out IntPtr feature);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssEvaluate(IntPtr context, IntPtr feature, IntPtr colour, IntPtr depth, IntPtr motion, IntPtr output,
            int renderWidth, int renderHeight, float jitterX, float jitterY, int reset, float frameMilliseconds);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern void DlssReleaseFeature(IntPtr feature);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern void DlssShutdown(IntPtr device);

        /// <summary>A quick check, without loading anything, for whether it is worth offering DLSS on this system.</summary>
        public static bool IsSupported(Device? device)
        {
            if ((device == null) || !File.Exists(LibraryPath("CodeWalker.DLSS.dll")) || !File.Exists(LibraryPath("nvngx_dlss.dll")))
            {
                return false;
            }
            using var dxgi = device.QueryInterface<SharpDX.DXGI.Device>();
            using var adapter = dxgi.Adapter;
            return adapter.Description.VendorId == 0x10DE; //NVIDIA
        }

        private static string LibraryPath(string name) => Path.Combine(AppContext.BaseDirectory, name);


        public DlssMode Mode { get; private set; }
        public Size2 RenderSize { get; private set; }
        public GpuTexture? Output { get; private set; }
        /// <summary>Texture LOD bias for the scene, so it is textured for the output size rather than the render size.</summary>
        public float MipBias { get; private set; }

        private readonly Device device;
        private readonly VertexShader quadVS;
        private readonly PixelShader motionPS;
        private readonly PixelShader depthPS;
        private readonly InputLayout layout;
        private readonly UnitQuad quad;
        private readonly GpuVarsBuffer<UpscaleVars> vars;
        private readonly DepthStencilState dsWrite;
        private readonly DepthStencilState dsDisabled;
        private GpuTexture? motion;
        private IntPtr feature;
        private Size2 outputSize;
        private bool failed;

        private Camera? sceneCamera; //this frame's jittered camera
        private Camera? currentCamera; //and what it was made from
        private Camera? previousCamera;
        private Vector2 jitter;
        private int jitterIndex;
        private int jitterCount = 1;
        private bool reset = true;

        private DlssUpscaler(Device device, DlssMode mode)
        {
            this.device = device;
            Mode = mode;

            byte[] vsbytes = PathUtil.ReadAllBytes("Shaders\\PPFinalPassVS.cso");
            quadVS = new VertexShader(device, vsbytes);
            motionPS = new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\UpscaleMotionPS.cso"));
            depthPS = new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\UpscaleDepthPS.cso"));
            quad = new UnitQuad(device, true);
            layout = new InputLayout(device, vsbytes, quad.GetLayout());
            vars = new GpuVarsBuffer<UpscaleVars>(device);
            dsDisabled = DXUtility.CreateDepthStencilState(device, false, DepthWriteMask.Zero);
            var desc = DepthStencilStateDescription.Default();
            desc.DepthComparison = Comparison.Always;
            dsWrite = new DepthStencilState(device, desc);
        }

        /// <summary>Starts DLSS, or returns null when the libraries, driver or GPU cannot run it.</summary>
        public static DlssUpscaler? Create(Device device, DlssMode mode)
        {
            if (!IsSupported(device))
            {
                return null;
            }
            try
            {
                if (DlssInit(device.NativePointer, Path.GetTempPath()) != Success)
                {
                    return null;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
            return new DlssUpscaler(device, mode);
        }

        public void Dispose()
        {
            ReleaseBuffers();
            dsDisabled.Dispose();
            dsWrite.Dispose();
            vars.Dispose();
            layout.Dispose();
            quad.Dispose();
            depthPS.Dispose();
            motionPS.Dispose();
            quadVS.Dispose();
            DlssShutdown(device.NativePointer);
        }

        private void ReleaseBuffers()
        {
            if (feature != IntPtr.Zero)
            {
                DlssReleaseFeature(feature);
                feature = IntPtr.Zero;
            }
            Output?.Dispose();
            Output = null;
            motion?.Dispose();
            motion = null;
            outputSize = default;
        }

        /// <summary>Changes the mode from the next frame. Much faster than starting again.</summary>
        public void SetMode(DlssMode mode)
        {
            Mode = mode;
            ReleaseBuffers();
        }

        /// <summary>Drops the accumulated history, for when the next frame shows something unrelated to the last one.</summary>
        public void Reset()
        {
            reset = true;
        }

        /// <summary>Gets ready to render a frame. Returns false if this one has to be rendered without upscaling.</summary>
        public bool BeginFrame(DeviceContext context, int width, int height)
        {
            sceneCamera = null;
            if (outputSize != new Size2(width, height))
            {
                ReleaseBuffers();
                outputSize = new Size2(width, height);
                failed = !CreateBuffers(context, width, height);
            }
            if (failed)
            {
                return false;
            }
            jitterIndex = (jitterIndex + 1) % jitterCount;
            jitter = new Vector2(Halton(jitterIndex + 1, 2) - 0.5f, Halton(jitterIndex + 1, 3) - 0.5f);
            return true;
        }

        private bool CreateBuffers(DeviceContext context, int width, int height)
        {
            int quality = Mode switch //NVSDK_NGX_PerfQuality_Value
            {
                DlssMode.Performance => 0,
                DlssMode.Balanced => 1,
                _ => 2,
            };
            if ((DlssGetRenderSize(quality, width, height, out int w, out int h) != Success) || (w <= 0) || (h <= 0))
            {
                return false; //eg the window is too small
            }
            if (DlssCreateFeature(context.NativePointer, quality, w, h, width, height, out feature) != Success)
            {
                feature = IntPtr.Zero;
                return false;
            }
            RenderSize = new Size2(w, h);
            Output = new GpuTexture(device, width, height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float, true);
            motion = new GpuTexture(device, w, h, Format.R16G16_Float);
            float scale = (float)w / width;
            MipBias = MathF.Log2(scale) - 1.0f;
            jitterCount = (int)MathF.Ceiling(8.0f / (scale * scale));
            reset = true;
            return true;
        }

        private static float Halton(int index, int radix)
        {
            float result = 0.0f;
            float fraction = 1.0f / radix;
            while (index > 0)
            {
                result += (index % radix) * fraction;
                index /= radix;
                fraction /= radix;
            }
            return result;
        }

        /// <summary>The camera to render this frame's scene with. The given camera is unchanged, so picking and overlays keep using it.</summary>
        public Camera GetSceneCamera(Camera camera)
        {
            if (sceneCamera == null)
            {
                currentCamera = camera.Clone();
                sceneCamera = camera.Clone();
                var offset = Matrix.Identity;
                offset.M41 = 2.0f * jitter.X / RenderSize.Width;
                offset.M42 = -2.0f * jitter.Y / RenderSize.Height;
                sceneCamera.ProjMatrix = Matrix.Multiply(camera.ProjMatrix, offset);
                sceneCamera.ViewProjMatrix = Matrix.Multiply(camera.ViewProjMatrix, offset);
                sceneCamera.ViewProjInvMatrix = Matrix.Invert(sceneCamera.ViewProjMatrix);
            }
            return sceneCamera;
        }

        /// <summary>Upscales the scene into Output, and leaves that bound for drawing overlays. The rasterizer state must be solid.</summary>
        public void Upscale(DeviceContext context, GpuTexture scene, float elapsed)
        {
            if ((currentCamera == null) || (Output == null) || (motion == null))
            {
                return;
            }
            if (IsCameraCut(previousCamera, currentCamera))
            {
                reset = true;
            }
            vars.Vars.ClipToPrevClip = Matrix.Transpose(GetClipToPrevClip(currentCamera, previousCamera ?? currentCamera));
            vars.Vars.RenderSize = new Vector2(RenderSize.Width, RenderSize.Height);
            vars.Vars.Jitter = jitter;
            vars.Update(context);

            context.OutputMerger.BlendState = null;
            context.OutputMerger.DepthStencilState = dsDisabled;
            motion.SetRenderTarget(context);
            DrawQuad(context, motionPS, scene, RenderSize);
            context.OutputMerger.SetRenderTargets((RenderTargetView?)null);

            int result = DlssEvaluate(context.NativePointer, feature, scene.Texture!.NativePointer, scene.Depth!.NativePointer,
                motion.Texture!.NativePointer, Output.Texture!.NativePointer, RenderSize.Width, RenderSize.Height,
                jitter.X, jitter.Y, reset ? 1 : 0, elapsed * 1000.0f);
            failed = (result != Success); //carry on without it from the next frame

            context.OutputMerger.DepthStencilState = dsWrite;
            context.OutputMerger.SetRenderTargets(Output.DSV);
            DrawQuad(context, depthPS, scene, outputSize);
            Output.SetRenderTarget(context);

            previousCamera = currentCamera;
            reset = false;
        }

        private void DrawQuad(DeviceContext context, PixelShader ps, GpuTexture scene, Size2 size)
        {
            context.Rasterizer.SetViewport(0, 0, size.Width, size.Height);
            context.VertexShader.Set(quadVS);
            context.PixelShader.Set(ps);
            vars.SetPSCBuffer(context, 0);
            context.PixelShader.SetShaderResource(0, scene.DepthSRV);
            context.InputAssembler.InputLayout = layout;
            quad.Draw(context);
            context.PixelShader.SetShaderResource(0, null);
            context.VertexShader.Set(null);
            context.PixelShader.Set(null);
        }

        private static bool IsCameraCut(Camera? previous, Camera current)
        {
            return (previous == null)
                || (previous.IsMapView != current.IsMapView)
                || (previous.IsOrthographic != current.IsOrthographic)
                || (Vector3.DistanceSquared(previous.Position, current.Position) > (CutDistance * CutDistance))
                || (Vector3.Dot(previous.ViewDirection, current.ViewDirection) < 0.7f);
        }

        /// <summary>
        /// Takes unjittered clip space from the current frame to the previous one. Each view-projection is relative to its own
        /// camera position. Uses doubles, as a rounding error here would move the whole image.
        /// </summary>
        public static Matrix GetClipToPrevClip(Camera current, Camera previous)
        {
            var inverse = Invert(ToDoubles(current.ViewProjMatrix));
            var translation = ToDoubles(Matrix.Identity);
            translation[3, 0] = (double)current.Position.X - previous.Position.X;
            translation[3, 1] = (double)current.Position.Y - previous.Position.Y;
            translation[3, 2] = (double)current.Position.Z - previous.Position.Z;
            var result = Multiply(Multiply(inverse, translation), ToDoubles(previous.ViewProjMatrix));
            var matrix = new Matrix();
            for (int i = 0; i < 16; i++)
            {
                matrix[i / 4, i % 4] = (float)result[i / 4, i % 4];
            }
            return matrix;
        }

        private static double[,] ToDoubles(Matrix matrix)
        {
            var result = new double[4, 4];
            for (int i = 0; i < 16; i++)
            {
                result[i / 4, i % 4] = matrix[i / 4, i % 4];
            }
            return result;
        }

        private static double[,] Multiply(double[,] a, double[,] b)
        {
            var result = new double[4, 4];
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    result[r, c] = (a[r, 0] * b[0, c]) + (a[r, 1] * b[1, c]) + (a[r, 2] * b[2, c]) + (a[r, 3] * b[3, c]);
                }
            }
            return result;
        }

        private static double[,] Invert(double[,] m)
        {
            //Gauss-Jordan elimination with partial pivoting
            var result = ToDoubles(Matrix.Identity);
            for (int c = 0; c < 4; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < 4; r++)
                {
                    if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c]))
                    {
                        pivot = r;
                    }
                }
                double scale = 1.0 / m[pivot, c];
                for (int i = 0; i < 4; i++)
                {
                    (m[c, i], m[pivot, i]) = (m[pivot, i], m[c, i]);
                    (result[c, i], result[pivot, i]) = (result[pivot, i], result[c, i]);
                    m[c, i] *= scale;
                    result[c, i] *= scale;
                }
                for (int r = 0; r < 4; r++)
                {
                    if (r == c)
                    {
                        continue;
                    }
                    double factor = m[r, c];
                    for (int i = 0; i < 4; i++)
                    {
                        m[r, i] -= factor * m[c, i];
                        result[r, i] -= factor * result[c, i];
                    }
                }
            }
            return result;
        }
    }

    /// <summary>Swaps texture samplers for copies with a LOD bias while the scene is being upscaled.</summary>
    public sealed class MipBiasSamplers(Device device) : IDisposable
    {
        private readonly Dictionary<SamplerState, SamplerState> biased = new();
        private float bias;

        public void SetBias(float value)
        {
            if (value != bias)
            {
                Dispose();
                bias = value;
            }
        }

        public SamplerState Get(SamplerState sampler)
        {
            if (bias == 0.0f)
            {
                return sampler;
            }
            if (!biased.TryGetValue(sampler, out var result))
            {
                var desc = sampler.Description;
                desc.MipLodBias += bias;
                result = new SamplerState(device, desc);
                biased.Add(sampler, result);
            }
            return result;
        }

        public void Dispose()
        {
            foreach (var sampler in biased.Values)
            {
                sampler.Dispose();
            }
            biased.Clear();
        }
    }
}
