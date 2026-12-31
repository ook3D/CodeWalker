using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Runtime.InteropServices;
using System.Text;
using Device = CodeWalker.Rendering.Direct3D12.Device;

namespace CodeWalker.Rendering
{
    /// <summary>AMD FSR Upscaling: version 4 on the Radeon GPUs that can run it, version 3.1 on any other GPU. See CodeWalker.FSR.</summary>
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
        private static extern int FsrCreateFeature(IntPtr fsr, int renderWidth, int renderHeight, int width, int height, out IntPtr feature);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern void FsrReleaseFeature(IntPtr fsr, IntPtr feature);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern void FsrGetVersion(IntPtr feature, byte[] version, int size);
        [DllImport("CodeWalker.FSR.dll")]
        private static extern int FsrEvaluate(IntPtr fsr, IntPtr feature, IntPtr list, IntPtr colour, IntPtr depth, IntPtr motion, IntPtr output,
            float jitterX, float jitterY, int reset, float frameMilliseconds, float nearPlane, float farPlane, float verticalFov);

        private readonly IntPtr fsr;
        private IntPtr feature;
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

        public override string Description => $"{Mode.GetName()} ({version})";

        protected override bool GetRenderSize(UpscaleQuality quality, Size2 output, out Size2 render)
        {
            int result = FsrGetRenderSize(fsr, (int)quality + 1, output.Width, output.Height, out int w, out int h); //FfxApiUpscaleQualityMode
            render = new Size2(w, h);
            return result == Success;
        }

        protected override bool CreateFeature(DeviceContext context, UpscaleQuality quality, Size2 render, Size2 output)
        {
            if (FsrCreateFeature(fsr, render.Width, render.Height, output.Width, output.Height, out feature) != Success)
            {
                feature = IntPtr.Zero;
                return false;
            }
            var name = new byte[32];
            FsrGetVersion(feature, name, name.Length);
            version = Encoding.ASCII.GetString(name).TrimEnd('\0');
            return true;
        }

        protected override void ReleaseFeature()
        {
            if (feature != IntPtr.Zero)
            {
                var unused = feature;
                WhenUnused(() => FsrReleaseFeature(fsr, unused));
                feature = IntPtr.Zero;
            }
        }

        protected override bool Evaluate(DeviceContext context, GpuTexture scene, Camera camera, Vector2 jitter, bool reset, float milliseconds)
        {
            return context.RecordExternal([scene.Texture!, scene.Depth!, motion!.Texture!], Output!.Texture!, list =>
                FsrEvaluate(fsr, feature, list, scene.Texture!.NativePointer, scene.Depth!.NativePointer,
                    motion.Texture!.NativePointer, Output.Texture!.NativePointer, jitter.X, jitter.Y,
                    reset ? 1 : 0, milliseconds, camera.ZNear, camera.ZFar, camera.FieldOfView) == Success);
        }

        protected override void Shutdown()
        {
            WhenUnused(() => FsrDestroy(fsr));
        }
    }
}
