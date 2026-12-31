// Loaded into CodeWalker.exe with DOTNET_STARTUP_HOOKS. It drives the app through one scene by reflection, so the app
// needs no changes, then saves the client area as the screen shows it. Nothing here touches the graphics API: the
// context objects are only passed through to FrameBenchmark.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class StartupHook
{
    public static void Initialize()
    {
        var scene = Environment.GetEnvironmentVariable("CW_REF_SCENE");
        if (string.IsNullOrEmpty(scene))
        {
            return;
        }
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null); //not for child processes
        RenderReference.Harness.CatchErrors();
        new Thread(() => RenderReference.Harness.Run(scene)) { IsBackground = true }.Start();
    }
}

namespace RenderReference
{
    public class SceneProxy : DispatchProxy
    {
        public object Target;

        protected override object Invoke(MethodInfo method, object[] args)
        {
            bool frame = method.Name == "RenderScene";
            if (frame)
            {
                Harness.Guard(() => Harness.BeforeFrame(args[0]));
            }
            var result = method.Invoke(Target, args);
            if (frame)
            {
                Harness.Guard(() => Harness.AfterFrame(args[0]));
            }
            return result;
        }
    }

    internal static class Harness
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        private const double PinnedTime = 1000.0;
        private const int WarmFrames = 300;

        private static JsonElement scene;
        private static string kind;
        private static string output;
        private static Assembly app;
        private static Form form;
        private static object renderer;
        private static Type bench;
        private static IntPtr window;
        private static IntPtr previousForeground;
        private static readonly Stopwatch clock = Stopwatch.StartNew();

        private static int step;
        private static int frozenFrames;
        private static long lastFrame;
        private static double stableSince;
        private static double stepStart;
        private static string lastCounts = "";
        private static readonly List<double> frameTimes = [];
        private static long[] cpuStart;
        private static double otherCpu = -1;
        private static bool captured;
        private static readonly Dictionary<string, object> info = [];

        public static void Run(string sceneFile)
        {
            try
            {
                previousForeground = GetForegroundWindow();
                scene = JsonDocument.Parse(File.ReadAllText(sceneFile)).RootElement;
                kind = scene.GetProperty("kind").GetString();
                output = Environment.GetEnvironmentVariable("CW_FRAME_BENCH");
                Directory.CreateDirectory(output);

                string mainName = kind switch { "world" => "WorldForm", "ped" => "PedsForm", "vehicle" => "VehicleForm", _ => "MenuForm" };
                var main = WaitForForm(mainName);
                app = main.GetType().Assembly;
                bench = app.GetType("CodeWalker.Rendering.FrameBenchmark", true);
                if (kind == "world")
                {
                    SetUpWorldScene();
                }
                if (mainName == "MenuForm")
                {
                    OpenModelViewer(main);
                }
                else
                {
                    Attach(main);
                }
                Thread.Sleep(TimeSpan.FromSeconds(Num(scene, "timeout", 240)));
                Fail("timed out in step " + step);
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        public static void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        //An error in the app ends the run as failed. Without this, Windows Forms leaves a dialog on the user's screen.
        //The handler belongs to the thread that adds it: here the main thread, which runs the app's windows.
        public static void CatchErrors()
        {
            output = Environment.GetEnvironmentVariable("CW_FRAME_BENCH");
            Application.ThreadException += (_, e) => Fail("Unhandled in the app: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail("Unhandled in the app: " + e.ExceptionObject);
        }

        private static void Fail(string message)
        {
            Directory.CreateDirectory(output);
            File.AppendAllText(Path.Combine(output, "harness-error.txt"), message + Environment.NewLine);
            Environment.Exit(2);
        }

        private static Form WaitForForm(string name)
        {
            while (true)
            {
                try
                {
                    var found = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().Name == name);
                    if (found is { IsHandleCreated: true })
                    {
                        return found;
                    }
                }
                catch (InvalidOperationException)
                {
                    //the collection changed while it was read
                }
                Thread.Sleep(20);
            }
        }

        private static void Attach(Form target)
        {
            form = target;
            renderer = Get(form, "Renderer");
            var dxman = Get(renderer, "DXMan");
            var field = dxman.GetType().GetField("dxform", All) ?? throw new MissingFieldException("DXManager.dxform");
            var create = typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2);
            var proxy = create.MakeGenericMethod(field.FieldType, typeof(SceneProxy)).Invoke(null, null);
            ((SceneProxy)proxy).Target = field.GetValue(dxman);
            field.SetValue(dxman, proxy);
        }

        private static void OpenModelViewer(Form menu)
        {
            Form viewer = null;
            menu.Invoke(() =>
            {
                menu.Hide();
                var type = app.GetType("CodeWalker.Forms.ModelForm", true);
                viewer = (Form)Activator.CreateInstance(type, new object[] { null });
                viewer.Show();
            });
            Attach(viewer);
            var cache = Get(viewer, "gameFileCache");
            var folder = FindType("GTAFolder");
            var keys = FindType("GTA5Keys");
            var settings = app.GetType("CodeWalker.Properties.Settings", true);
            var key = Get(GetStatic(settings, "Default"), "Key");
            Call(keys, "LoadFromPath", GetStatic(folder, "CurrentGTAFolder"), GetStatic(folder, "IsGen9"), key);
            Action<string> log = _ => { };
            Call(cache, "Init", log, log);
            new Thread(() =>
            {
                while (true)
                {
                    Call(cache, "BeginFrame");
                    if (!(bool)Call(cache, "ContentThreadProc"))
                    {
                        Thread.Sleep(10);
                    }
                }
            }) { IsBackground = true }.Start();
        }

        private static void SetUpWorldScene()
        {
            var scenes = (Array)GetStatic(bench, "scenes");
            var type = scenes.GetType().GetElementType();
            var vector = type.GetConstructors(All).Select(c => c.GetParameters()).First(p => p.Length > 3)[1].ParameterType;
            object Vec(string name) => Activator.CreateInstance(vector, scene.GetProperty(name).EnumerateArray().Select(v => (object)v.GetSingle()).ToArray());
            var ctor = type.GetConstructors(All).First(c => c.GetParameters().Length == 6);
            scenes.SetValue(ctor.Invoke([scenes.GetValue(0) is { } first ? Get(first, "Name") : "city", Vec("position"), Vec("target"), (float)Num(scene, "hour", 12), Activator.CreateInstance(vector), 0f]), 0);
        }

        public static void BeforeFrame(object context)
        {
            if (step == 0)
            {
                step = 1;
                form.BeginInvoke(SetUpWindow);
            }
            if (kind == "world")
            {
                WorldFrame();
            }
            else
            {
                ViewerFrame(context);
            }
        }

        public static void AfterFrame(object context)
        {
            if (kind != "world" && step == 4)
            {
                var phase = app.GetType("CodeWalker.Rendering.GpuPhase", true);
                Call(bench, "GpuLap", context, Enum.Parse(phase, "Upscale"));
                Call(bench, "GpuLap", context, Enum.Parse(phase, "Post"));
                Call(bench, "EndScene", renderer, context);
            }
        }

        //The FrameBenchmark in the app moves the camera, records and freezes; this adds overlays and takes the picture.
        private static void WorldFrame()
        {
            string state = GetStatic(bench, "state").ToString();
            int frames = (int)GetStatic(bench, "stateFrames");
            bool overlays = scene.TryGetProperty("overlays", out var on) && on.GetBoolean();
            if (state == "Settle" && step == 1)
            {
                step = 2;
                if (overlays)
                {
                    form.BeginInvoke(() =>
                    {
                        ((CheckBox)Get(form, "PathsCheckBox")).Checked = true;
                        var mode = Get(renderer, "boundsmode").GetType();
                        Set(renderer, "boundsmode", Enum.Parse(mode, "Box"));
                    });
                }
            }
            else if (state == "Record" && step == 2)
            {
                step = 3;
                cpuStart = CpuTimes();
                if (overlays)
                {
                    form.BeginInvoke(() => Guard(SelectEntity));
                }
            }
            else if (state == "Freeze")
            {
                if (step == 3)
                {
                    step = 4;
                    otherCpu = OtherCpu(cpuStart);
                    ResetUpscaler();
                }
                if (frames == 20)
                {
                    form.BeginInvoke(HideControls);
                }
                if (frames >= 45 && !captured)
                {
                    Capture();
                }
            }
        }

        private static void ViewerFrame(object context)
        {
            var cache = TryGet(form, "GameFileCache") ?? Get(form, "gameFileCache");
            var renderCache = Get(renderer, "RenderableCache");
            if (step == 1)
            {
                var weather = Get(renderer, "weather");
                bool listed = kind switch
                {
                    "ped" => ((ComboBox)Get(form, "PedNameComboBox")).Items.Count > 0,
                    "vehicle" => ((ComboBox)Get(form, "VehicleModelComboBox")).Items.Count > 0,
                    _ => true,
                };
                if ((bool)Get(cache, "IsInited") && listed
                    && (!(bool)Get(renderer, "renderskydome") || (bool)Get(weather, "Inited"))) //no sky, no weather
                {
                    if (stepStart == 0)
                    {
                        stepStart = clock.Elapsed.TotalSeconds;
                    }
                    else if (clock.Elapsed.TotalSeconds - stepStart > 3) //after the viewer's own default selection
                    {
                        step = 2;
                        stepStart = clock.Elapsed.TotalSeconds;
                        form.BeginInvoke(() => Guard(() => Load(cache)));
                    }
                }
            }
            else if (step == 2)
            {
                string counts = $"{Get(renderCache, "LoadedRenderableCount")}/{Get(renderCache, "LoadedTextureCount")}";
                if (counts != lastCounts || (int)Get(renderCache, "TotalQueueLength") != 0)
                {
                    lastCounts = counts;
                    stableSince = clock.Elapsed.TotalSeconds;
                }
                //stable counts alone would accept an empty view
                bool ready = (int)Get(renderCache, "LoadedTextureCount") > 0 && kind switch
                {
                    "particle" => Get(form, "particleEffect") != null,
                    "model" => (TryGet(form, "Ydr") ?? TryGet(form, "Yft")) is { } file && (bool)Get(file, "Loaded") && Drawn() > 0,
                    _ => Drawn() > 0,
                };
                if (ready && clock.Elapsed.TotalSeconds - stableSince > 5 && clock.Elapsed.TotalSeconds - stepStart > 10)
                {
                    step = 3;
                    var camera = Get(renderer, "camera");
                    foreach (var name in new[] { "TargetRotation", "CurrentRotation" })
                    {
                        var field = camera.GetType().GetField(name, All);
                        var value = field.GetValue(camera);
                        Set(value, "X", (float)Num(scene, "yaw", 3.14));
                        Set(value, "Y", (float)Num(scene, "pitch", 0.2));
                        field.SetValue(camera, value);
                    }
                    if (scene.TryGetProperty("distanceScale", out var scale))
                    {
                        float distance = (float)Get(camera, "TargetDistance") * scale.GetSingle();
                        Set(camera, "TargetDistance", distance);
                        Set(camera, "CurrentDistance", distance);
                    }
                    if (scene.TryGetProperty("distance", out var metres))
                    {
                        Set(camera, "TargetDistance", metres.GetSingle());
                        Set(camera, "CurrentDistance", metres.GetSingle());
                    }
                    if (scene.TryGetProperty("lookHeight", out var height) && TryGet(camera, "FollowEntity") is { } followed)
                    {
                        var position = Get(followed, "Position");
                        Set(position, "Z", height.GetSingle());
                        Set(followed, "Position", position);
                    }
                    Set(camera, "UpdateProj", true);
                    stepStart = clock.Elapsed.TotalSeconds;
                }
            }
            else if (step == 3 && clock.Elapsed.TotalSeconds - stepStart > 3) //the camera eases into place
            {
                if (kind == "particle")
                {
                    //the random streams have advanced by however many frames ran so far: start them again
                    var effect = Get(form, "particleEffect");
                    Set(effect, "rnd", new Random(1));
                    foreach (var emitter in (IEnumerable)Get(effect, "Emitters"))
                    {
                        Set(emitter, "noiseRnd", new Random(2));
                    }
                    Call(Get(form, "particleEffect"), "SeekTo", (float)Num(scene, "particleTime", 1.5));
                    Set(form, "particlePlaying", false);
                }
                step = 4;
                stepStart = clock.Elapsed.TotalSeconds;
            }
            if (step != 4)
            {
                return;
            }

            Call(renderer, "PinClock", PinnedTime);
            if (kind == "ped")
            {
                Set(form, "ClipPlayTime", Num(scene, "clipTime", 1.0));
            }
            //auto exposure adapts over frame time: let it settle on the fixed scene before stopping time
            if (clock.Elapsed.TotalSeconds - stepStart < 12)
            {
                return;
            }
            ((Stopwatch)Get(form, "frametimer")).Reset(); //the frame advances by no time at all
            frozenFrames++;
            long now = Stopwatch.GetTimestamp();
            var gpu = (IList)GetStatic(bench, "gpuFrames");
            if (frozenFrames == WarmFrames)
            {
                cpuStart = CpuTimes();
                gpu.Clear();
            }
            else if (frozenFrames > WarmFrames)
            {
                frameTimes.Add((now - lastFrame) * 1000.0 / Stopwatch.Frequency);
            }
            lastFrame = now;
            int wanted = (int)Num(scene, "frames", 1000);
            if (frameTimes.Count == wanted)
            {
                otherCpu = OtherCpu(cpuStart);
                info["frameMs"] = Stats(frameTimes);
                var totals = gpu.Cast<double[]>().Select(r => r[0]).ToList();
                if (totals.Count > 0)
                {
                    info["gpuMs"] = Stats(totals);
                }
                form.BeginInvoke(HideControls);
            }
            else if (frameTimes.Count == wanted + 30)
            {
                Capture();
                Environment.Exit(0);
            }

            //GPU timestamps, through the benchmark's own queries
            var states = bench.GetNestedType("State", All);
            Set(bench, "state", Enum.Parse(states, "Record"));
            Set(bench, "stateFrames", 1000);
            Call(bench, "BeginGpuFrame", context);
        }

        private static void Load(object cache)
        {
            string name = scene.GetProperty("model").GetString();
            if (kind == "ped")
            {
                ((ComboBox)Get(form, "PedNameComboBox")).Text = name;
                Call(form, "LoadPed");
            }
            else if (kind == "vehicle")
            {
                var combo = (ComboBox)Get(form, "VehicleModelComboBox");
                combo.Text = name;
                Call(form, "LoadVehicle");
            }
            else
            {
                var jenk = FindType("JenkHash");
                uint hash = (uint)Call(jenk, "GenHash", name.ToLowerInvariant());
                object file;
                if (kind == "model")
                {
                    file = Call(cache, "GetYdr", hash) ?? Call(cache, "GetYft", hash) ?? throw new InvalidOperationException("No drawable called " + name);
                }
                else
                {
                    //the last copy in load order wins, as in the game
                    object entry = null;
                    foreach (var rpf in (IEnumerable)Get(cache, "AllRpfs"))
                    {
                        foreach (var e in (IEnumerable)Get(rpf, "AllEntries") ?? Array.Empty<object>())
                        {
                            var path = (string)Get(e, "Path");
                            if ((string)Get(e, "NameLower") == name.ToLowerInvariant() + ".ypt" && !path.Contains("ptfx_lo.rpf") && !path.Contains("ptfx_hi.rpf"))
                            {
                                entry = e;
                            }
                        }
                    }
                    var yptType = FindType("YptFile");
                    var rpfman = Get(cache, "RpfMan");
                    var getFile = rpfman.GetType().GetMethods().First(m => m.Name == "GetFile" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(entry));
                    file = getFile.MakeGenericMethod(yptType).Invoke(rpfman, [entry]);
                }
                new Thread(() =>
                {
                    while (kind == "model" && !(bool)Get(file, "Loaded"))
                    {
                        Thread.Sleep(20);
                    }
                    form.BeginInvoke(() => Guard(() =>
                    {
                        var load = form.GetType().GetMethods().First(m => (m.Name == (kind == "model" ? "LoadModel" : "LoadParticles")) && m.GetParameters()[0].ParameterType == file.GetType());
                        load.Invoke(form, [file]);
                        if (kind == "particle")
                        {
                            var effects = (Array)Get(file, "AllEffects");
                            var names = effects.Cast<object>().Select(e => Get(e, "Name")?.ToString() ?? "").ToList();
                            File.WriteAllLines(Path.Combine(output, "effects.txt"), names);
                            string effect = scene.GetProperty("effect").GetString();
                            int index = names.FindIndex(n => n.Equals(effect, StringComparison.OrdinalIgnoreCase));
                            if (index < 0)
                            {
                                throw new InvalidOperationException("No effect called " + effect);
                            }
                            ((ComboBox)Get(form, "ParticleEffectComboBox")).SelectedIndex = index + 1; //0 is "(none)"
                        }
                    }));
                }) { IsBackground = true }.Start();
            }
        }

        //picks the same entity each run: the nearest one of a reasonable size to the given point
        private static void SelectEntity()
        {
            var point = scene.GetProperty("select").EnumerateArray().Select(v => v.GetSingle()).ToArray();
            var found = new List<(double Distance, string Ymap, int Index, object Entity, object Archetype)>();
            lock (Get(renderer, "RenderSyncRoot") is Lock sync ? sync : new Lock())
            {
                foreach (var ymap in (IEnumerable)Get(renderer, "VisibleYmaps"))
                {
                    if (TryGet(ymap, "AllEntities") is not Array entities)
                    {
                        continue;
                    }
                    foreach (var entity in entities)
                    {
                        var archetype = entity == null ? null : Get(entity, "Archetype");
                        if (archetype == null)
                        {
                            continue;
                        }
                        float radius = (float)Get(archetype, "BSRadius");
                        if (radius < 6 || radius > 40)
                        {
                            continue;
                        }
                        var position = Get(entity, "Position");
                        double distance = Math.Sqrt(new[] { "X", "Y", "Z" }.Select((axis, i) => Math.Pow((float)Get(position, axis) - point[i], 2)).Sum());
                        found.Add((Math.Round(distance, 2), Get(ymap, "Name")?.ToString(), (int)Get(entity, "Index"), entity, archetype));
                    }
                }
            }
            var pick = found.OrderBy(f => f.Distance).ThenBy(f => f.Ymap, StringComparer.Ordinal).ThenBy(f => f.Index).First();
            var selectionType = FindType("MapSelection");
            var selection = Activator.CreateInstance(selectionType);
            var box = selectionType.GetProperty("AABB").PropertyType;
            Set(selection, "WorldForm", form);
            Set(selection, "EntityDef", pick.Entity);
            Set(selection, "Archetype", pick.Archetype);
            Set(selection, "AABB", Activator.CreateInstance(box, Get(pick.Archetype, "BBMin"), Get(pick.Archetype, "BBMax")));
            var select = form.GetType().GetMethods(All).First(m => m.Name == "SelectItem");
            select.Invoke(form, [selection, false, false, true]);
            info["selected"] = $"{Get(pick.Archetype, "Name")} in {pick.Ymap} #{pick.Index}";
        }

        private static void ResetUpscaler()
        {
            var upscaler = TryGet(Get(renderer, "shaders"), "upscaler");
            if (upscaler != null)
            {
                Call(upscaler, "Reset");
                Set(upscaler, "jitterIndex", 0);
            }
        }

        private static void SetUpWindow()
        {
            form.WindowState = FormWindowState.Normal;
            form.FormBorderStyle = FormBorderStyle.None;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = Screen.PrimaryScreen.Bounds.Location;
            form.ClientSize = new Size(1920, 1080);
            HideControls();
            window = form.Handle;
            SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13); //topmost, without moving, sizing or activating
            EnableWindow(window, false); //the user's mouse and keyboard must not reach the scene
            if (previousForeground != IntPtr.Zero)
            {
                SetForegroundWindow(previousForeground);
            }
        }

        private static void HideControls()
        {
            foreach (Control control in form.Controls)
            {
                control.Visible = false;
            }
        }

        //on the render thread, between frames: the screen holds the last presented one
        private static void Capture()
        {
            captured = true;
            Thread.Sleep(700);
            var origin = new Point(0, 0);
            ClientToScreen(window, ref origin);
            GetClientRect(window, out var client);
            var size = new Size(client.Right, client.Bottom);
            using (var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(origin, Point.Empty, size);
                }
                bitmap.Save(Path.Combine(output, "screen.png"), ImageFormat.Png);
            }
            var renderCache = Get(renderer, "RenderableCache");
            info["client"] = $"{size.Width}x{size.Height}";
            info["coveredBy"] = WindowsAbove(new Rectangle(origin, size));
            info["otherCpuPercent"] = Math.Round(otherCpu, 1);
            info["upscaling"] = Get(Get(renderer, "shaders"), "UpscalerDescription");
            info["loadedRenderables"] = Get(renderCache, "LoadedRenderableCount");
            info["loadedTextures"] = Get(renderCache, "LoadedTextureCount");
            info["drawnGeometries"] = Drawn();
            if (kind == "particle")
            {
                info["particles"] = Call(Get(form, "particleEffect"), "TotalParticleCount");
            }
            info["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
            File.WriteAllText(Path.Combine(output, "run.json"), JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static int Drawn() => (int)Get(Get(renderer, "shaders"), "RenderedGeometries");

        private static List<string> WindowsAbove(Rectangle area)
        {
            var found = new List<string>();
            for (var other = GetWindow(window, 3); other != IntPtr.Zero; other = GetWindow(other, 3)) //3: the one above
            {
                GetWindowThreadProcessId(other, out int pid);
                if (pid == Environment.ProcessId || !IsWindowVisible(other) || !GetWindowRect(other, out var r))
                {
                    continue;
                }
                DwmGetWindowAttribute(other, 14, out int cloaked, sizeof(int));
                var overlap = Rectangle.Intersect(area, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
                if (cloaked == 0 && overlap.Width > 0 && overlap.Height > 0)
                {
                    var name = new System.Text.StringBuilder(128);
                    GetClassName(other, name, name.Capacity);
                    found.Add($"{name} {overlap}");
                }
            }
            return found;
        }

        private static Dictionary<string, double> Stats(List<double> values)
        {
            var sorted = values.Order().ToArray();
            double At(double p) => Math.Round(sorted[(int)Math.Min(sorted.Length * p, sorted.Length - 1)], 3);
            return new() { ["median"] = At(0.5), ["p95"] = At(0.95), ["frames"] = sorted.Length };
        }

        private static long[] CpuTimes()
        {
            GetSystemTimes(out long idle, out long kernel, out long user);
            return [idle, kernel + user, Process.GetCurrentProcess().TotalProcessorTime.Ticks];
        }

        //CPU used by everything but this process, as a percentage of the machine
        private static double OtherCpu(long[] start)
        {
            var end = CpuTimes();
            double total = Math.Max(end[1] - start[1], 1);
            return Math.Max(0, (total - (end[0] - start[0]) - (end[2] - start[2])) * 100.0 / total);
        }

        private static double Num(JsonElement element, string name, double fallback) =>
            element.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;

        private static Type FindType(string name) =>
            AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name.StartsWith("CodeWalker", StringComparison.Ordinal))
                .SelectMany(a => a.GetTypes())
                .FirstOrDefault(t => t.Name == name) ?? throw new TypeLoadException(name);

        private static MemberInfo Member(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var flags = All | BindingFlags.DeclaredOnly;
                var found = (MemberInfo)t.GetField(name, flags) ?? t.GetProperty(name, flags);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private static object Read(MemberInfo member, object target) =>
            member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target);

        private static object TryGet(object target, string name) =>
            Member(target.GetType(), name) is { } member ? Read(member, target) : null;

        private static object Get(object target, string name) =>
            Read(Member(target.GetType(), name) ?? throw new MissingMemberException(target.GetType().Name, name), target);

        private static object GetStatic(Type type, string name) =>
            Read(Member(type, name) ?? throw new MissingMemberException(type.Name, name), null);

        private static void Set(object target, string name, object value)
        {
            var type = target as Type ?? target.GetType();
            var instance = target is Type ? null : target;
            var member = Member(type, name) ?? throw new MissingMemberException(type.Name, name);
            if (member is FieldInfo field)
            {
                field.SetValue(instance, value);
            }
            else
            {
                ((PropertyInfo)member).SetValue(instance, value);
            }
        }

        private static object Call(object target, string name, params object[] args)
        {
            var type = target as Type ?? target.GetType();
            var method = type.GetMethods(All).FirstOrDefault(m => m.Name == name && !m.IsGenericMethodDefinition
                && m.GetParameters().Length == args.Length
                && m.GetParameters().Zip(args).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)))
                ?? throw new MissingMethodException(type.Name, name);
            return method.Invoke(target is Type ? null : target, args);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr window, bool enable);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int count);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    }
}
