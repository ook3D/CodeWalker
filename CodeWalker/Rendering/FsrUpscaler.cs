using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Runtime.InteropServices;
using System.Text;
using Device = CodeWalker.Rendering.Direct3D12.Device;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// AMD FSR Upscaling: version 4 on the Radeon GPUs that can run it, version 3.1 on any other GPU. It runs in D3D12, so
    /// the textures it uses are shared with that. See CodeWalker.FSR.
    /// </summary>
    public sealed class FsrUpscaler : SceneUpscaler
    {
        private const int Success = 0; //FFX_API_RETURN_OK

        [DllImport("CodeWalker.FSR.dll")]
        private static extern IntPtr FsrCreate(IntPtr device);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern void FsrDestroy(IntPtr fsr);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern int FsrGetRenderSize(IntPtr fsr, int quality, int width, int height, out int renderWidth, out int renderHeight);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern int FsrCreateFeature(IntPtr fsr, int renderWidth, int renderHeight, int width, int height, IntPtr motion, IntPtr output);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern void FsrReleaseFeature(IntPtr fsr);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern void FsrGetVersion(IntPtr fsr, byte[] version, int size);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern int FsrEvaluate(IntPtr fsr, IntPtr context, IntPtr colour, IntPtr depth, float jitterX, float jitterY,
            int reset, float frameMilliseconds, float nearPlane, float farPlane, float verticalFov);

        private readonly IntPtr fsr;
        private string version = string.Empty;

        private FsrUpscaler(Device device, UpscaleMode mode, IntPtr fsr) : base(device, mode)
        {
            this.fsr = fsr;
        }

        public static bool IsSupported(Device? device)
        {
            return (device != null) && (GetVendorId(device) != 0x1414) //the software renderer, which is too slow for it
                && HasLibraries("CodeWalker.FSR.dll", "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll");
        }

        internal static FsrUpscaler? Start(Device device, UpscaleMode mode)
        {
            var fsr = FsrCreate(device.NativePointer);
            return (fsr != IntPtr.Zero) ? new FsrUpscaler(device, mode, fsr) : null;
        }

        protected override bool SharesTextures => true;

        public override string Description => $"{Mode.GetName()} ({version})";

        protected override bool GetRenderSize(UpscaleQuality quality, Size2 output, out Size2 render)
        {
            int result = FsrGetRenderSize(fsr, (int)quality + 1, output.Width, output.Height, out int w, out int h); //FfxApiUpscaleQualityMode
            render = new Size2(w, h);
            return result == Success;
        }

        protected override bool CreateFeature(DeviceContext context, UpscaleQuality quality, Size2 render, Size2 output)
        {
            if (FsrCreateFeature(fsr, render.Width, render.Height, output.Width, output.Height, motion!.Texture!.NativePointer, Output!.Texture!.NativePointer) != Success)
            {
                return false;
            }
            var name = new byte[32];
            FsrGetVersion(fsr, name, name.Length);
            version = Encoding.ASCII.GetString(name).TrimEnd('\0');
            return true;
        }

        protected override void ReleaseFeature()
        {
            FsrReleaseFeature(fsr);
        }

        protected override bool Evaluate(DeviceContext context, GpuTexture scene, Camera camera, Vector2 jitter, bool reset, float milliseconds)
        {
            return FsrEvaluate(fsr, context.NativePointer, scene.Texture!.NativePointer, scene.Depth!.NativePointer, jitter.X, jitter.Y,
                reset ? 1 : 0, milliseconds, camera.ZNear, camera.ZFar, camera.FieldOfView) == Success;
        }

        protected override void Shutdown()
        {
            FsrDestroy(fsr);
        }
    }
}
