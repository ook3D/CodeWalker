using CodeWalker.GameFiles;
using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CodeWalker.Rendering
{
    //CPU phases of a world view frame, in the order they run. A lap charges everything since the previous lap to a phase.
    internal enum FramePhase
    {
        LockWait, Update, BeginRender, Sky, VisibleYmaps, LodUpdate, EntitySubmit, WorldExtras, Selection,
        GroupBatches, Shadow, Solid, Forward, Lights, Atmosphere, Overlays, Post, CacheSync, Present, Count
    }

    //GPU timestamps, in the order they are issued. Each measures the work since the previous one.
    internal enum GpuPhase { Start, SkyAndClear, Shadow, Solid, Forward, Lights, Atmosphere, Upscale, Post, Count }

    /// <summary>
    /// World view frame benchmark. Off unless the CW_FRAME_BENCH environment variable names an output folder: Enabled is a
    /// static readonly false then, so the JIT drops the calls. When on, it drives the camera through fixed scenes, records
    /// CPU phases, GPU timestamps, draws and allocations with the inactive throttle bypassed, saves a frame of each
    /// scene for visual comparison, then exits the process.
    /// CW_FRAME_BENCH_SIZE (eg 1920x1080) sets the render size, CW_FRAME_BENCH_SCENES (eg city,wide) picks scenes and
    /// CW_FRAME_BENCH_FRAMES the frames recorded for each.
    /// </summary>
    internal static class FrameBenchmark
    {
        private static readonly string OutputPath = Environment.GetEnvironmentVariable("CW_FRAME_BENCH") ?? string.Empty;
        public static readonly bool Enabled = OutputPath.Length > 0;

        private sealed record Scene(string Name, Vector3 Position, Vector3 Target, float Hour, Vector3 FlyTo = default, float FlySeconds = 0);

        private static readonly Scene[] AllScenes =
        [
            new("city", new Vector3(215, -1040, 75), new Vector3(-60, -780, 60), 12),
            new("wide", new Vector3(-250, -2200, 650), new Vector3(0, -600, 100), 12),
            new("street", new Vector3(170, -1000, 32), new Vector3(210, -850, 34), 12),
            new("night", new Vector3(215, -1040, 75), new Vector3(-60, -780, 60), 23),
            new("fly", new Vector3(300, -1500, 90), new Vector3(100, -700, 60), 12, new Vector3(-100, -300, 120), 15),
        ];

        private enum State { WaitReady, Settle, Record, Freeze }

        private const float Step = 1.0f / 60.0f;
        private const double PinnedTime = 1000.0; //clock value for the saved frames, so animations match between runs
        private const int FreezeFrames = 60;
        private const int GpuRing = 6;

        private static readonly Scene[] scenes = Enabled ? PickScenes() : [];
        private static readonly int frameLimit = int.TryParse(Environment.GetEnvironmentVariable("CW_FRAME_BENCH_FRAMES"), out int n) ? n : 1000;
        private static readonly List<double[]> frames = [];
        private static readonly List<double[]> gpuFrames = [];
        private static readonly StringBuilder report = new();
        private static readonly double[] laps = new double[(int)FramePhase.Count];
        private static readonly Query[,] timestamps = new Query[GpuRing, (int)GpuPhase.Count];
        private static readonly Query[] disjoints = new Query[GpuRing];
        private static readonly bool[] gpuPending = new bool[GpuRing];

        private static Renderer? owner;
        private static State state = State.WaitReady;
        private static int sceneIndex;
        private static int stateFrames;
        private static int idleFrames;
        private static long stateStart;
        private static long lastLap;
        private static long frameAllocStart;
        private static long totalAllocStart;
        private static readonly int[] gcStart = new int[3];
        private static int gpuFrame;
        private static bool gpuOpen;
        private static bool particles;

        public static int Entities; //entities submitted this frame
        public static int ShadowDraws; //geometries drawn into the shadow cascades this frame

        private static Scene[] PickScenes()
        {
            var names = Environment.GetEnvironmentVariable("CW_FRAME_BENCH_SCENES")?.Split(',');
            return names == null ? AllScenes : AllScenes.Where(s => names.Contains(s.Name)).ToArray();
        }

        public static void Lap(FramePhase phase)
        {
            if (!Enabled)
            {
                return;
            }
            long now = Stopwatch.GetTimestamp();
            laps[(int)phase] += (now - lastLap) * 1000.0 / Stopwatch.Frequency;
            lastLap = now;
        }

        public static void GpuLap(DeviceContext context, GpuPhase phase)
        {
            if (!Enabled)
            {
                return;
            }
            if (gpuOpen)
            {
                context.End(timestamps[gpuFrame % GpuRing, (int)phase]);
            }
        }

        /// <summary>Starts a frame, with the render lock held. Returns the elapsed time the scene should advance by.</summary>
        public static float BeginFrame(Renderer renderer, DeviceContext context, Entity camEntity, GameFileCache cache, bool ready)
        {
            owner = renderer;
            var camera = renderer.camera;
            var scene = scenes[Math.Min(sceneIndex, scenes.Length - 1)];
            float elapsed = Step;
            double seconds = Stopwatch.GetElapsedTime(stateStart).TotalSeconds;
            stateFrames++;

            if (state == State.WaitReady)
            {
                if (stateFrames == 1)
                {
                    Resize(renderer);
                }
                if (ready)
                {
                    StartScene(renderer, scene);
                }
            }
            else if (state == State.Settle)
            {
                bool idle = (cache.QueueLength == 0) && (renderer.RenderableCache.TotalQueueLength == 0);
                idleFrames = idle ? idleFrames + 1 : 0;
                if (((seconds > 12.0) && (idleFrames > 300)) || (seconds > 90.0))
                {
                    if (seconds > 90.0)
                    {
                        report.AppendLine("WARNING: streaming did not settle in " + scene.Name);
                    }
                    GC.Collect();
                    SetState(State.Record);
                    frames.Clear();
                    gpuFrames.Clear();
                    totalAllocStart = GC.GetTotalAllocatedBytes();
                    for (int i = 0; i < 3; i++)
                    {
                        gcStart[i] = GC.CollectionCount(i);
                    }
                    seconds = 0;
                }
            }
            else if (state == State.Freeze)
            {
                renderer.PinClock(PinnedTime);
                if (stateFrames == 1)
                {
                    renderer.SortDrawOrder();
                }
                elapsed = 0;
            }

            if (state != State.WaitReady)
            {
                float t = ((scene.FlySeconds > 0) && (state == State.Record)) ? Math.Min((float)seconds / scene.FlySeconds, 1.0f) : 0.0f;
                var pos = (scene.FlySeconds > 0) ? Vector3.Lerp(scene.Position, scene.FlyTo, t) : scene.Position;
                var forward = Vector3.Normalize(scene.Target - scene.Position);
                var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, forward));
                var basis = Matrix.Identity;
                basis.Row1 = new Vector4(right, 0);
                basis.Row2 = new Vector4(Vector3.Cross(forward, right), 0);
                basis.Row3 = new Vector4(forward, 0);
                camEntity.Position = pos;
                camera.SetAuthoredPose(pos, Quaternion.RotationMatrix(basis));
            }

            BeginGpuFrame(context);
            return elapsed;
        }

        /// <summary>Ends a frame just before Present, while the back buffer still holds it.</summary>
        public static void EndScene(Renderer renderer, DeviceContext context)
        {
            if (gpuOpen)
            {
                context.End(disjoints[gpuFrame % GpuRing]);
                gpuPending[gpuFrame % GpuRing] = true;
                gpuFrame++;
                gpuOpen = false;
            }
            if ((state == State.Freeze) && (stateFrames >= FreezeFrames))
            {
                SaveFrame(renderer.DXMan, context, Path.Combine(OutputPath, scenes[sceneIndex].Name + ".png"));
                NextScene(renderer);
            }
        }

        /// <summary>Ends the frame's timing, after Present.</summary>
        public static void EndFrame()
        {
            if (owner is not { } renderer)
            {
                return;
            }
            Lap(FramePhase.Present);
            long alloc = GC.GetAllocatedBytesForCurrentThread();
            if (state == State.Record)
            {
                var row = new double[laps.Length + 5];
                laps.CopyTo(row, 0);
                row[laps.Length] = laps.Sum();
                row[laps.Length + 1] = renderer.shaders.RenderedGeometries;
                row[laps.Length + 2] = ShadowDraws;
                row[laps.Length + 3] = Entities;
                row[laps.Length + 4] = (alloc - frameAllocStart) / 1024.0;
                if (stateFrames > 1)
                {
                    frames.Add(row); //the first frame includes the forced collection
                }

                var scene = scenes[sceneIndex];
                bool done = (scene.FlySeconds > 0)
                    ? (Stopwatch.GetElapsedTime(stateStart).TotalSeconds >= scene.FlySeconds)
                    : (frames.Count >= frameLimit);
                if (done)
                {
                    WriteScene(renderer, scene);
                    if (scene.FlySeconds > 0)
                    {
                        NextScene(renderer);
                    }
                    else
                    {
                        particles = renderer.renderparticlefx;
                        renderer.renderparticlefx = false; //random, so never the same twice
                        SetState(State.Freeze);
                    }
                }
            }
            Array.Clear(laps);
            frameAllocStart = GC.GetAllocatedBytesForCurrentThread();
            lastLap = Stopwatch.GetTimestamp();
        }

        private static void Resize(Renderer renderer)
        {
            var size = Environment.GetEnvironmentVariable("CW_FRAME_BENCH_SIZE")?.Split('x');
            if (size?.Length != 2)
            {
                return;
            }
            var form = renderer.OwnerForm;
            form.BeginInvoke(() =>
            {
                form.WindowState = FormWindowState.Normal;
                form.FormBorderStyle = FormBorderStyle.None; //a frame would not fit on the screen at its full size
                form.Location = Screen.PrimaryScreen!.Bounds.Location;
                form.ClientSize = new System.Drawing.Size(int.Parse(size[0]), int.Parse(size[1]));
            });
        }

        private static void SetState(State value)
        {
            state = value;
            stateFrames = 0;
            idleFrames = 0;
            stateStart = Stopwatch.GetTimestamp();
        }

        private static void StartScene(Renderer renderer, Scene scene)
        {
            renderer.SetTimeOfDay(scene.Hour);
            SetState(State.Settle);
        }

        private static void NextScene(Renderer renderer)
        {
            if (state == State.Freeze)
            {
                renderer.renderparticlefx = particles;
            }
            sceneIndex++;
            if (sceneIndex < scenes.Length)
            {
                StartScene(renderer, scenes[sceneIndex]);
                return;
            }
            File.WriteAllText(Path.Combine(OutputPath, "summary.txt"), report.ToString());
            Environment.Exit(0);
        }

        private static void BeginGpuFrame(DeviceContext context)
        {
            int slot = gpuFrame % GpuRing;
            if (disjoints[slot] == null)
            {
                disjoints[slot] = new Query(context.Device, new QueryDescription { Type = QueryType.TimestampDisjoint });
                for (int i = 0; i < (int)GpuPhase.Count; i++)
                {
                    timestamps[slot, i] = new Query(context.Device, new QueryDescription { Type = QueryType.Timestamp });
                }
            }
            if (gpuPending[slot])
            {
                gpuPending[slot] = false;
                if (context.GetData(disjoints[slot], AsynchronousFlags.DoNotFlush, out QueryDataTimestampDisjoint disjoint) && !disjoint.Disjoint)
                {
                    var row = new double[(int)GpuPhase.Count];
                    bool ok = context.GetData(timestamps[slot, 0], AsynchronousFlags.DoNotFlush, out long first);
                    long prev = first;
                    for (int i = 1; ok && (i < row.Length); i++)
                    {
                        ok = context.GetData(timestamps[slot, i], AsynchronousFlags.DoNotFlush, out long next);
                        row[i] = (next - prev) * 1000.0 / disjoint.Frequency;
                        prev = next;
                    }
                    row[0] = (prev - first) * 1000.0 / disjoint.Frequency; //whole frame
                    if (ok && (state == State.Record) && (stateFrames > GpuRing))
                    {
                        gpuFrames.Add(row);
                    }
                }
            }
            context.Begin(disjoints[slot]);
            gpuOpen = true;
            GpuLap(context, GpuPhase.Start);
        }

        private static void WriteScene(Renderer renderer, Scene scene)
        {
            var ic = CultureInfo.InvariantCulture;
            int phases = laps.Length;
            var names = Enum.GetNames<FramePhase>().Take(phases).Concat(["FRAME ms", "geometries", "  shadow geoms", "entities", "render alloc KB"]).ToArray();
            var buffer = renderer.DXMan.backbuffer!.Description;
            double allocated = (GC.GetTotalAllocatedBytes() - totalAllocStart) / 1024.0 / Math.Max(frames.Count, 1);

            report.AppendLine(string.Create(ic, $"== {scene.Name} {buffer.Width}x{buffer.Height} hour={scene.Hour} weather={renderer.weathertype} upscaling={renderer.shaders.UpscalerDescription} frames={frames.Count} gpuframes={gpuFrames.Count} process alloc KB/frame={allocated:F1} GCs={GC.CollectionCount(0) - gcStart[0]}/{GC.CollectionCount(1) - gcStart[1]}/{GC.CollectionCount(2) - gcStart[2]}"));
            void Row(string name, IEnumerable<double> values)
            {
                var sorted = values.Order().ToArray();
                if (sorted.Length == 0)
                {
                    return;
                }
                double At(double p) => sorted[(int)Math.Min(sorted.Length * p, sorted.Length - 1)];
                report.AppendLine(string.Create(ic, $"{name,-18} median {At(0.5),9:F3}  p95 {At(0.95),9:F3}  p99 {At(0.99),9:F3}  mean {sorted.Average(),9:F3}"));
            }
            for (int i = 0; i < names.Length; i++)
            {
                Row(names[i], frames.Select(f => f[i]));
            }
            for (int i = 0; i < (int)GpuPhase.Count; i++)
            {
                Row("GPU " + ((i == 0) ? "TOTAL" : ((GpuPhase)i).ToString()), gpuFrames.Select(f => f[i]));
            }
            report.AppendLine();

            Directory.CreateDirectory(OutputPath);
            File.WriteAllText(Path.Combine(OutputPath, "summary.txt"), report.ToString());
            File.WriteAllLines(Path.Combine(OutputPath, scene.Name + ".csv"),
                frames.Select(f => string.Join(',', f.Select(v => v.ToString("F4", ic)))).Prepend(string.Join(',', names)));
        }

        private static void SaveFrame(DXManager dxman, DeviceContext context, string path)
        {
            var desc = dxman.backbuffer!.Description;
            bool multisampled = desc.SampleDescription.Count > 1;
            desc.Format = Format.R8G8B8A8_UNorm;
            desc.SampleDescription = new SampleDescription(1, 0);
            desc.BindFlags = BindFlags.None;
            using var resolved = new Texture2D(context.Device, desc);
            if (multisampled)
            {
                context.ResolveSubresource(dxman.backbuffer, 0, resolved, 0, desc.Format);
            }
            else
            {
                context.CopyResource(dxman.backbuffer, resolved);
            }
            desc.Usage = ResourceUsage.Staging;
            desc.CpuAccessFlags = CpuAccessFlags.Read;
            using var staging = new Texture2D(context.Device, desc);
            context.CopyResource(resolved, staging);
            var box = context.MapSubresource(staging, 0, MapMode.Read, MapFlags.None);
            using var bitmap = new System.Drawing.Bitmap(desc.Width, desc.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var bits = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, desc.Width, desc.Height),
                System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
            var row = new byte[desc.Width * 4];
            for (int y = 0; y < desc.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(box.DataPointer + (y * box.RowPitch), row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 4)
                {
                    (row[x], row[x + 2]) = (row[x + 2], row[x]); //RGBA to BGRA
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, bits.Scan0 + (y * bits.Stride), row.Length);
            }
            bitmap.UnlockBits(bits);
            context.UnmapSubresource(staging, 0);
            Directory.CreateDirectory(OutputPath);
            bitmap.Save(path);
        }
    }
}
