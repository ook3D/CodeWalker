using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Device = CodeWalker.Rendering.Direct3D12.Device;

namespace CodeWalker.Rendering
{
    public struct UpscaleVars
    {
        public Matrix ClipToPrevClip;
        public Vector2 RenderSize;
        public Vector2 Jitter;
    }

    /// <summary>
    /// Temporal upscaling for the world view. The scene is rendered at RenderSize with a jittered camera, then
    /// Upscale writes it to Output at the back buffer size, along with a matching depth buffer for the overlays.
    /// Only for use on the render thread, as the upscalers are not thread safe and use the immediate context.
    /// </summary>
    public abstract class SceneUpscaler : IDisposable
    {
        private const int SmallestRenderSize = 32; //in both directions, as the FSR SDK fails to make its smaller textures for a tiny one
        private const float CutDistance = 100.0f; //camera movement in one frame that counts as a teleport

        /// <summary>A quick check, without loading anything, for whether it is worth offering an upscaler on this system.</summary>
        public static bool IsSupported(UpscalerType type, Device? device)
        {
            return type switch
            {
                UpscalerType.Dlss => DlssUpscaler.IsSupported(device),
                UpscalerType.Fsr => FsrUpscaler.IsSupported(device),
                _ => false,
            };
        }

        /// <summary>Starts the upscaler for a mode, or returns null when the libraries, driver or GPU cannot run it.</summary>
        public static SceneUpscaler? Create(Device device, UpscaleMode mode)
        {
            if (!IsSupported(mode.GetUpscaler(), device))
            {
                return null;
            }
            device.ThrowIfLost(); //the SDKs can crash on such a device, and it is not their fault either
            try
            {
                SceneUpscaler? upscaler = (mode.GetUpscaler() == UpscalerType.Dlss) ? DlssUpscaler.Start(device, mode) : FsrUpscaler.Start(device, mode);
                if (upscaler == null)
                {
                    device.ThrowIfLost();
                }
                return upscaler;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
        }

        protected static bool HasLibraries(params string[] names)
        {
            return names.All(name => File.Exists(Path.Combine(AppContext.BaseDirectory, name)));
        }

        protected static int GetVendorId(Device device)
        {
            return (int)device.Adapter.VendorId;
        }


        public UpscaleMode Mode { get; private set; }
        public Size2 RenderSize { get; private set; }
        public GpuTexture? Output { get; private set; }
        /// <summary>Texture LOD bias for the scene, so it is textured for the output size rather than the render size.</summary>
        public float MipBias { get; private set; }

        protected readonly Device device;
        private readonly VertexShader quadVS;
        private readonly PixelShader motionPS;
        private readonly PixelShader depthPS;
        private readonly PixelShader copyPS;
        private readonly SamplerState copySampler;
        private readonly InputLayout layout;
        private readonly UnitQuad quad;
        private readonly GpuVarsBuffer<UpscaleVars> vars;
        private readonly GpuVarsBuffer<DeferredSSAAPSVars> copyVars;
        private readonly DepthStencilState dsWrite;
        private readonly DepthStencilState dsDisabled;
        protected GpuTexture? motion;
        private bool hasFeature;
        private Size2 outputSize;
        private bool failed;

        private Camera? sceneCamera; //this frame's jittered camera
        private Camera? currentCamera; //and what it was made from
        private Camera? previousCamera;
        private Vector2 jitter;
        private int jitterIndex;
        private int jitterCount = 1;
        private bool reset = true;

        protected SceneUpscaler(Device device, UpscaleMode mode)
        {
            this.device = device;
            Mode = mode;

            byte[] vsbytes = PathUtil.ReadAllBytes("Shaders\\PPFinalPassVS.cso");
            quadVS = new VertexShader(device, vsbytes);
            motionPS = new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\UpscaleMotionPS.cso"));
            depthPS = new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\UpscaleDepthPS.cso"));
            copyPS = new PixelShader(device, PathUtil.ReadAllBytes("Shaders\\PPSSAAPS.cso"));
            copySampler = DXUtility.CreateSamplerState(device, TextureAddressMode.Clamp, new Color4(0), Comparison.Always, Filter.MinMagMipLinear, 0, 0, 0, 0);
            quad = new UnitQuad(device, true);
            layout = new InputLayout(device, vsbytes, quad.GetLayout());
            vars = new GpuVarsBuffer<UpscaleVars>(device);
            copyVars = new GpuVarsBuffer<DeferredSSAAPSVars>(device);
            copyVars.Vars.SampleCount = 1;
            copyVars.Vars.SampleMult = 1.0f;
            dsDisabled = DXUtility.CreateDepthStencilState(device, false, DepthWriteMask.Zero);
            var desc = DepthStencilStateDescription.Default();
            desc.DepthComparison = Comparison.Always;
            dsWrite = new DepthStencilState(device, desc);
        }

        //the size to render the scene at, or false if there is none for this output size
        protected abstract bool GetRenderSize(UpscaleQuality quality, Size2 output, out Size2 render);
        //gets ready to upscale between two sizes. Everything it made goes in ReleaseFeature, also after returning false
        protected abstract bool CreateFeature(DeviceContext context, UpscaleQuality quality, Size2 render, Size2 output);
        protected abstract void ReleaseFeature();
        //writes the scene to Output. The motion and jitter are in render pixels
        protected abstract bool Evaluate(DeviceContext context, GpuTexture scene, Camera camera, Vector2 jitter, bool reset, float milliseconds);
        protected abstract void Shutdown();

        //the GPU can still be busy with the last frames, which use what the SDKs made. Runs these in the order they came in
        protected void WhenUnused(Action release)
        {
            device.RetireNative(new Released(release));
        }

        private sealed class Released(Action release) : IDisposable
        {
            public void Dispose()
            {
                release();
            }
        }

        /// <summary>For reports: what is upscaling, with its version if known.</summary>
        public virtual string Description => Mode.GetName();

        public void Dispose()
        {
            ReleaseBuffers();
            dsDisabled.Dispose();
            dsWrite.Dispose();
            copyVars.Dispose();
            vars.Dispose();
            layout.Dispose();
            quad.Dispose();
            copySampler.Dispose();
            copyPS.Dispose();
            depthPS.Dispose();
            motionPS.Dispose();
            quadVS.Dispose();
            Shutdown();
        }

        private void ReleaseBuffers()
        {
            if (hasFeature)
            {
                ReleaseFeature();
                hasFeature = false;
            }
            Output?.Dispose();
            Output = null;
            motion?.Dispose();
            motion = null;
            outputSize = default;
        }

        /// <summary>Changes the mode, to one for the same upscaler, from the next frame. Much faster than starting again.</summary>
        public void SetMode(UpscaleMode mode)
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
                device.ThrowIfLost();
                outputSize = new Size2(width, height);
                failed = !CreateBuffers(context, width, height);
                if (failed)
                {
                    device.ThrowIfLost();
                }
            }
            if (failed)
            {
                return false;
            }
            jitterIndex = (jitterIndex + 1) % jitterCount;
            jitter = GetJitter(jitterIndex);
            return true;
        }

        private bool CreateBuffers(DeviceContext context, int width, int height)
        {
            var output = new Size2(width, height);
            if (!GetRenderSize(Mode.GetQuality(), output, out var render) || (render.Width < SmallestRenderSize) || (render.Height < SmallestRenderSize))
            {
                return false; //eg the window is too small
            }
            RenderSize = render;
            Output = new GpuTexture(device, width, height, Format.R16G16B16A16_Float, 1, 0, true, Format.D32_Float, true);
            motion = new GpuTexture(device, render.Width, render.Height, Format.R16G16_Float, 1, 0, false, Format.Unknown);
            hasFeature = true;
            if (!CreateFeature(context, Mode.GetQuality(), render, output))
            {
                return false;
            }
            MipBias = GetMipBias(render.Width, width);
            jitterCount = GetJitterCount(render.Width, width);
            reset = true;
            return true;
        }

        public static float GetMipBias(int renderWidth, int width) => MathF.Log2((float)renderWidth / width) - 1.0f;

        /// <summary>How many frames it takes for the jitter to cover each output pixel eight times.</summary>
        public static int GetJitterCount(int renderWidth, int width)
        {
            float scale = (float)renderWidth / width;
            return (int)MathF.Ceiling(8.0f / (scale * scale));
        }

        /// <summary>The offset of a frame in render pixels, within half a pixel each way.</summary>
        public static Vector2 GetJitter(int index) => new(Halton(index + 1, 2) - 0.5f, Halton(index + 1, 3) - 0.5f);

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

        /// <summary>
        /// Upscales the scene into Output, and leaves that bound for drawing overlays. The rasterizer state must be solid.
        /// Returns false if the upscaler failed. Output then has the scene just stretched, so the view is never blank.
        /// </summary>
        public bool Upscale(DeviceContext context, GpuTexture scene, float elapsed)
        {
            if ((currentCamera == null) || (Output == null) || (motion == null))
            {
                return true;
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
            vars.SetPSCBuffer(context, 0);
            DrawQuad(context, motionPS, scene.DepthSRV, RenderSize);
            context.OutputMerger.SetRenderTargets((RenderTargetView?)null);

            failed = !Evaluate(context, scene, currentCamera, jitter, reset, elapsed * 1000.0f); //carry on without it from the next frame
            if (failed)
            {
                device.ThrowIfLost();
            }

            context.OutputMerger.DepthStencilState = dsWrite;
            context.OutputMerger.SetRenderTargets(Output.DSV);
            vars.SetPSCBuffer(context, 0);
            DrawQuad(context, depthPS, scene.DepthSRV, outputSize);
            if (failed)
            {
                copyVars.Update(context);
                copyVars.SetPSCBuffer(context, 0);
                context.PixelShader.SetSampler(0, copySampler);
                context.OutputMerger.DepthStencilState = dsDisabled;
                context.OutputMerger.SetRenderTargets(Output.RTV);
                DrawQuad(context, copyPS, scene.SRV, outputSize);
            }
            Output.SetRenderTarget(context);

            previousCamera = currentCamera;
            reset = false;
            return !failed;
        }

        private void DrawQuad(DeviceContext context, PixelShader ps, ShaderResourceView? texture, Size2 size)
        {
            context.Rasterizer.SetViewport(0, 0, size.Width, size.Height);
            context.VertexShader.Set(quadVS);
            context.PixelShader.Set(ps);
            context.PixelShader.SetShaderResource(0, texture);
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
