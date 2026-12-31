using System;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CodeWalker.Rendering.Direct3D12;
using Color = SharpDX.Color;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using DriverType = SharpDX.Direct3D.DriverType;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using SharpDX;
using SharpDX.Direct3D;

namespace CodeWalker.Rendering
{
    public class DXManager
    {
        private DXForm? dxform;

        public Device? device { get; private set; }
        public DeviceContext? context { get; private set; }
        public SwapChain? swapchain { get; private set; }
        public Texture2D? backbuffer { get; private set; }
        public Texture2D? depthbuffer { get; private set; }
        public RenderTargetView? targetview { get; private set; }
        public DepthStencilView? depthview { get; private set; }
        private RenderTargetView? linearOutputView;

        // Offscreen render target swap (used by minimap tile export). Use an RGBA8
        // typeless colour texture when rendering both HDR and direct scene output.
        private Texture2D? savedBackbuffer;
        private Texture2D? savedDepthbuffer;
        private RenderTargetView? savedTargetview;
        private DepthStencilView? savedDepthview;
        private ViewportF savedViewport;
        private bool exportActive;

        public void PushExportTargets(Texture2D tex, RenderTargetView rtv, Texture2D depth, DepthStencilView dsv, int width, int height)
        {
            if (exportActive) return;
            linearOutputView?.Dispose();
            linearOutputView = null;
            savedBackbuffer = backbuffer;
            savedDepthbuffer = depthbuffer;
            savedTargetview = targetview;
            savedDepthview = depthview;
            savedViewport = Viewport;
            backbuffer = tex;
            depthbuffer = depth;
            targetview = rtv;
            depthview = dsv;
            Viewport = new ViewportF(0, 0, width, height, 0.0f, 1.0f);
            exportActive = true;
        }

        public void PopExportTargets()
        {
            if (!exportActive) return;
            linearOutputView?.Dispose();
            linearOutputView = null;
            backbuffer = savedBackbuffer;
            depthbuffer = savedDepthbuffer;
            targetview = savedTargetview;
            depthview = savedDepthview;
            Viewport = savedViewport;
            savedBackbuffer = null;
            savedDepthbuffer = null;
            savedTargetview = null;
            savedDepthview = null;
            exportActive = false;
        }

        private volatile bool Running = false;
        private volatile bool Rendering = false;
        private volatile bool Resizing = false;
        private object syncroot = new object(); //for thread safety
        public int multisamplecount { get; private set; } = 4; //should be a setting..
        public int multisamplequality { get; private set; } = 0; //should be a setting...
        public Color clearcolour { get; private set; } = new Color(0.2f, 0.4f, 0.6f, 1.0f); //gross
        private System.Drawing.Size beginSize;
        private ViewportF Viewport;
        private bool autoStartLoop = false;

        /// <summary>Where compiled pipelines are kept between runs. Null keeps them in memory only, for tests.</summary>
        internal static string? PipelineCacheFolder { get; set; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeWalker", "PipelineCache");

        private const int MaxFailedFrames = 10; //in a row, before giving up on the view
        private int failed;

        /// <summary>Set when the view has stopped for good, eg after the graphics device was lost.</summary>
        public bool HasFailed => Volatile.Read(ref failed) != 0;

        public bool Init(DXForm form, bool autostart = true)
        {
            dxform = form;
            autoStartLoop = autostart;

            try
            {
                Device.PipelineCacheFolder = PipelineCacheFolder;

                device = new Device(DriverType.Hardware, DeviceCreationFlags.None);
                context = device.ImmediateContext;

                try
                {
                    CreateSwapChain();
                }
                catch (Exception) when (multisamplecount > 1 && device.Lost == null)
                {
                    //try again without antialiasing
                    ReleaseRenderBuffers();
                    swapchain?.Dispose();
                    swapchain = null;
                    multisamplecount = 1;
                    multisamplequality = 0;
                    CreateSwapChain();
                }

                dxform.Form.Load += Dxform_Load;
                dxform.Form.FormClosing += Dxform_FormClosing;
                dxform.Form.ClientSizeChanged += Dxform_ClientSizeChanged;
                dxform.Form.ResizeBegin += DxForm_ResizeBegin;
                dxform.Form.ResizeEnd += DxForm_ResizeEnd;

                if (autostart)
                {
                    dxform.InitScene(device);
                }

                return true;
            }
            catch (Exception ex)
            {
                ReleaseRenderBuffers();
                swapchain?.Dispose();
                swapchain = null;
                context = null;
                device?.Dispose();
                device = null;
                MessageBox.Show(GetStartFailureText(ex), "CodeWalker - Error!");
                return false;
            }
        }

        internal static string GetStartFailureText(Exception ex)
        {
            return "The 3D view could not be started, because Direct3D 12 is not available.\n\n"
                + "CodeWalker needs:\n"
                + "- Windows 10 or 11\n"
                + "- a graphics card that supports Direct3D 12 (feature level 11_0 or higher)\n"
                + "- the current driver from the maker of the graphics card\n\n"
                + "If your graphics card supports Direct3D 12, installing its current driver usually helps. "
                + "A remote desktop or a virtual machine may not offer the graphics card to programs.\n\n"
                + "Reason: " + ex.Message;
        }

        private void CreateSwapChain()
        {
            var form = dxform!.Form;
            swapchain = new SwapChain(device!, form.Handle, form.ClientSize.Width, form.ClientSize.Height,
                Format.R8G8B8A8_UNorm, new SampleDescription(multisamplecount, multisamplequality));
            CreateRenderBuffers();
        }

        /// <summary>
        /// Stops the view and says so in it, once. The window itself keeps working, so that work can still be saved.
        /// May be called on any thread.
        /// </summary>
        private void Fail(Exception ex)
        {
            Running = false;
            if (Interlocked.Exchange(ref failed, 1) != 0)
            {
                return;
            }
            var error = device?.Lost ?? ex; //later calls fail for reasons that only follow from the loss
            LodDiag.Report("The 3D view has stopped: " + error);
            var form = dxform!.Form;
            try
            {
                form.BeginInvoke(() => ShowFailure(form, error));
            }
            catch (InvalidOperationException)
            {
                //the window has closed
            }
        }

        internal static string GetFailureText(Exception ex)
        {
            return ex is DeviceLostException lost
                ? "The 3D view has stopped, because the graphics card or its driver stopped working:\n" + lost.Reason + "\n\n"
                    + "Save your work, then restart CodeWalker. If this happens again, install the current graphics driver.\n\n"
                    + "Click here to copy the details."
                : "The 3D view has stopped, because of an error:\n" + ex.Message + "\n\n"
                    + "Save your work, then restart CodeWalker.\n\n"
                    + "Click here to copy the details.";
        }

        private static void ShowFailure(Form form, Exception ex)
        {
            if (form.IsDisposed)
            {
                return;
            }
            var label = new Label
            {
                Name = "RenderFailureLabel",
                Text = GetFailureText(ex),
                AutoSize = true,
                MaximumSize = new System.Drawing.Size(Math.Max(form.ClientSize.Width * 2 / 3, 200), 0),
                Padding = new Padding(16),
                BackColor = System.Drawing.Color.FromArgb(48, 48, 48),
                ForeColor = System.Drawing.Color.White,
                Cursor = Cursors.Hand,
            };
            label.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(ex.ToString());
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    //another program is using the clipboard
                }
            };
            void Centre()
            {
                label.Location = new System.Drawing.Point(Math.Max((form.ClientSize.Width - label.Width) / 2, 0), Math.Max((form.ClientSize.Height - label.Height) / 2, 0));
            }
            form.Controls.Add(label);
            label.BringToFront();
            Centre();
            form.ClientSizeChanged += (_, _) => Centre();
        }

        private void Cleanup()
        {
            Running = false;
            Thread.MemoryBarrier(); //the render thread sets Rendering then checks Running, so one of us must see the other
            int count = 0;
            while (Rendering && (count < 1000))
            {
                Thread.Sleep(1); //try to gracefully exit...
                count++;
            }

            dxform?.CleanupScene();

            if (context != null) context.ClearState();

            //dipose of all objects
            ReleaseRenderBuffers();
            if (swapchain != null) swapchain.Dispose();
            if (context != null) context.Dispose();
            if (device != null) device.Dispose();

            GC.Collect();
        }
        [MemberNotNull(nameof(dxform), nameof(device), nameof(context), nameof(swapchain))]
        private void EnsureInitialized()
        {
            if (dxform == null || device == null || context == null || swapchain == null)
                throw new InvalidOperationException("DirectX has not been initialized.");
        }

        private void ReleaseRenderBuffers()
        {
            linearOutputView?.Dispose();
            linearOutputView = null;
            targetview?.Dispose();
            targetview = null;
            backbuffer?.Dispose();
            backbuffer = null;
            depthview?.Dispose();
            depthview = null;
            depthbuffer?.Dispose();
            depthbuffer = null;
        }

        private void CreateRenderBuffers()
        {
            EnsureInitialized();
            ReleaseRenderBuffers();

            backbuffer = swapchain.GetBackBuffer();
            targetview = new RenderTargetView(device, backbuffer, new RenderTargetViewDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                Dimension = (multisamplecount > 1) ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D,
            });

            depthbuffer = new Texture2D(device, new Texture2DDescription()
            {
                Format = Format.D32_Float_S8X24_UInt,
                ArraySize = 1,
                MipLevels = 1,
                Width = backbuffer.Description.Width,
                Height = backbuffer.Description.Height,
                SampleDescription = new SampleDescription(multisamplecount, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.DepthStencil,
                CpuAccessFlags = CpuAccessFlags.None,
                OptionFlags = ResourceOptionFlags.None
            });

            depthview = new DepthStencilView(device, depthbuffer);

            Viewport.Width = (float)backbuffer.Description.Width;
            Viewport.Height = (float)backbuffer.Description.Height;
            Viewport.MinDepth = 0.0f;
            Viewport.MaxDepth = 1.0f;
            Viewport.X = 0;
            Viewport.Y = 0;
        }
        private void Resize()
        {
            EnsureInitialized();
            if (Resizing || HasFailed)
            {
                return;
            }
            int width = dxform.Form.ClientSize.Width;
            int height = dxform.Form.ClientSize.Height;
            try
            {
                lock (syncroot)
                {
                    ReleaseRenderBuffers();
                    swapchain.ResizeBuffers(width, height);
                    CreateRenderBuffers();
                }

                dxform.BuffersResized(width, height);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void Dxform_Load(object? sender, EventArgs e)
        {
            if (autoStartLoop)
            {
                StartRenderLoop();
            }
        }
        private void Dxform_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!e.Cancel)
            {
                if (dxform != null && !dxform.ConfirmQuit())
                {
                    e.Cancel = true;
                }
            }
            if (!e.Cancel)
            {
                Cleanup();
            }
        }
        private void Dxform_ClientSizeChanged(object? sender, EventArgs e)
        {
            Resize();
        }
        private void DxForm_ResizeBegin(object? sender, EventArgs e)
        {
            if (dxform == null) return;
            beginSize = dxform.Form.ClientSize;
            Resizing = true;
        }
        private void DxForm_ResizeEnd(object? sender, EventArgs e)
        {
            Resizing = false;
            if (dxform != null && dxform.Form.ClientSize != beginSize)
            {
                Resize();
            }
        }


        public void Start()
        {
            EnsureInitialized();
            dxform.InitScene(device);
            StartRenderLoop();
        }
        private void StartRenderLoop()
        {
            Running = !HasFailed;
            new Thread(new ThreadStart(RenderLoop)) { Name = "Render" }.Start();
        }
        private void RenderLoop()
        {
            EnsureInitialized();
            int failedFrames = 0;
            while (Running)
            {
                if (dxform.Form.WindowState == FormWindowState.Minimized)
                {
                    Thread.Sleep(10); //don't hog CPU when minimised
                    if (dxform.Form.IsDisposed) return; //if closed while minimised
                    continue;
                }
                //throttle FPS when the app isn't active - but only for top-level forms. A hosted viewport
                //(TopLevel==false, e.g. embedded in a WPF window via WindowsFormsHost) never owns Form.ActiveForm,
                //so this would otherwise sleep every frame and peg the preview at ~10 FPS.
                if (dxform.Form.TopLevel && (Form.ActiveForm == null) && !Resizing && !FrameBenchmark.Enabled)
                {
                    Thread.Sleep(100); //reduce the FPS when the app isn't active (maybe this should be configurable?)
                }

                Rendering = true;
                if (!Monitor.TryEnter(syncroot, 50))
                {
                    Rendering = false;
                    Thread.Sleep(10); //don't hog CPU when not able to render...
                    continue;
                }
                try
                {
                    if (!Running || dxform.Form.IsDisposed)
                    {
                        return; //cleanup has started, so the device could be disposed at any time
                    }
                    if (Resizing)
                    {
                        swapchain.Present(1); //just flip buffers when resizing; don't draw
                        continue;
                    }

                    context.OutputMerger.SetRenderTargets(depthview, targetview);
                    context.Rasterizer.SetViewport(0, 0, dxform.Form.ClientSize.Width, dxform.Form.ClientSize.Height);

                    dxform.RenderScene(context);

                    swapchain.Present(0); //no vsync
                    if (FrameBenchmark.Enabled)
                    {
                        FrameBenchmark.EndFrame();
                    }
                    failedFrames = 0;
                }
                catch (Exception ex)
                {
                    //one bad frame, eg because the scene was edited while it was drawn, need not end the view
                    failedFrames++;
                    if (device.Lost != null || failedFrames >= MaxFailedFrames)
                    {
                        Fail(ex);
                        return;
                    }
                    LodDiag.Report("A frame could not be drawn: " + ex);
                }
                finally
                {
                    Monitor.Exit(syncroot);
                    Rendering = false;
                }
            }
        }


        public void ClearRenderTarget(DeviceContext ctx)
        {
            ctx.ClearRenderTargetView(targetview, clearcolour);
            ctx.ClearDepthStencilView(depthview, DepthStencilClearFlags.Depth, 0.0f, 0);
        }
        public void ClearDepth(DeviceContext ctx)
        {
            ctx.ClearDepthStencilView(depthview, DepthStencilClearFlags.Depth, 0.0f, 0);
        }
        public void SetDefaultRenderTarget(DeviceContext ctx, bool encodeLinearColour = false)
        {
            // HDR's final shader already encodes display colour. Direct scene output
            // needs an sRGB view so both colour conversion and blending happen correctly.
            if (encodeLinearColour && linearOutputView == null)
            {
                var description = targetview!.Description;
                description.Format = Format.R8G8B8A8_UNorm_SRgb;
                linearOutputView = new RenderTargetView(device, backbuffer, description);
            }
            ctx.OutputMerger.SetRenderTargets(depthview, encodeLinearColour ? linearOutputView : targetview);
            ctx.Rasterizer.SetViewport(Viewport);
            //ctx.Rasterizer.State = RasterizerStateSolid;
        }





    }
}
