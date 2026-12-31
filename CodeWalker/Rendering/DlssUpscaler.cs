using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Device = CodeWalker.Rendering.Direct3D12.Device;

namespace CodeWalker.Rendering
{
    /// <summary>NVIDIA DLSS Super Resolution.</summary>
    public sealed class DlssUpscaler : SceneUpscaler
    {
        private const int Success = 1; //NVSDK_NGX_Result_Success

        [DllImport("CodeWalker.DLSS.dll", CharSet = CharSet.Unicode)]
        private static extern int DlssCreate(IntPtr device, string dataPath, out IntPtr dlss);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern void DlssDestroy(IntPtr dlss);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssGetRenderSize(IntPtr dlss, int quality, int width, int height, out int renderWidth, out int renderHeight);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssCreateFeature(IntPtr dlss, IntPtr list, int quality, int renderWidth, int renderHeight, int width, int height, out IntPtr feature);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern int DlssEvaluate(IntPtr dlss, IntPtr list, IntPtr feature, IntPtr colour, IntPtr depth, IntPtr motion, IntPtr output,
            int renderWidth, int renderHeight, float jitterX, float jitterY, int reset, float frameMilliseconds);
        [DllImport("CodeWalker.DLSS.dll")]
        private static extern void DlssReleaseFeature(IntPtr feature);

        private readonly IntPtr dlss;
        private IntPtr feature;

        private DlssUpscaler(Device device, UpscaleMode mode, IntPtr dlss) : base(device, mode)
        {
            this.dlss = dlss;
        }

        public static bool IsSupported(Device? device)
        {
            return (device != null) && (GetVendorId(device) == 0x10DE) //NVIDIA
                && HasLibraries("CodeWalker.DLSS.dll", "nvngx_dlss.dll");
        }

        internal static DlssUpscaler? Start(Device device, UpscaleMode mode)
        {
            return (DlssCreate(device.NativePointer, Path.GetTempPath(), out var dlss) == Success) ? new DlssUpscaler(device, mode, dlss) : null;
        }

        private static int GetNativeQuality(UpscaleQuality quality) => quality switch //NVSDK_NGX_PerfQuality_Value
        {
            UpscaleQuality.Performance => 0,
            UpscaleQuality.Balanced => 1,
            _ => 2,
        };

        protected override bool GetRenderSize(UpscaleQuality quality, Size2 output, out Size2 render)
        {
            int result = DlssGetRenderSize(dlss, GetNativeQuality(quality), output.Width, output.Height, out int w, out int h);
            render = new Size2(w, h);
            return result == Success;
        }

        protected override bool CreateFeature(DeviceContext context, UpscaleQuality quality, Size2 render, Size2 output)
        {
            return context.RecordExternal([], null, list =>
            {
                if (DlssCreateFeature(dlss, list, GetNativeQuality(quality), render.Width, render.Height, output.Width, output.Height, out feature) != Success)
                {
                    feature = IntPtr.Zero;
                }
                return feature != IntPtr.Zero;
            });
        }

        protected override void ReleaseFeature()
        {
            if (feature != IntPtr.Zero)
            {
                var unused = feature;
                WhenUnused(() => DlssReleaseFeature(unused));
                feature = IntPtr.Zero;
            }
        }

        protected override bool Evaluate(DeviceContext context, GpuTexture scene, Camera camera, Vector2 jitter, bool reset, float milliseconds)
        {
            return context.RecordExternal([scene.Texture!, scene.Depth!, motion!.Texture!], Output!.Texture!, list =>
                DlssEvaluate(dlss, list, feature, scene.Texture!.NativePointer, scene.Depth!.NativePointer,
                    motion.Texture!.NativePointer, Output.Texture!.NativePointer, RenderSize.Width, RenderSize.Height,
                    jitter.X, jitter.Y, reset ? 1 : 0, milliseconds) == Success);
        }

        protected override void Shutdown()
        {
            WhenUnused(() => DlssDestroy(dlss));
        }
    }
}
