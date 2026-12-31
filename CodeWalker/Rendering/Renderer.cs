using CodeWalker.GameFiles;
using CodeWalker.Properties;
using CodeWalker.World;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodeWalker.Rendering
{
    public partial class Renderer
    {
        private DXForm Form;
        private GameFileCache gameFileCache;
        private RenderableCache renderableCache;
        public RenderableCache RenderableCache { get { return renderableCache; } }

        private DXManager dxman = new DXManager();
        public DXManager DXMan { get { return dxman; } }
        private Device? currentdevice;
        public Device? Device { get { return currentdevice; } }
        private Lock rendersyncroot = new Lock();
        public Lock RenderSyncRoot { get { return rendersyncroot; } }

        private ShaderManager? shaderManager;
        public ShaderManager shaders { get => shaderManager ?? throw new InvalidOperationException("Renderer shaders have not been initialized."); set => shaderManager = value; }

        public Camera camera;

        private double currentRealTime = 0;
        private float currentElapsedTime = 0;
        private double frameSeconds = 0; //real frame time, limited like the renderable cache clock
        private int framecount = 0;
        private float fcelapsed = 0.0f;
        private int fps = 0;

        private DeviceContext? currentContext;
        private DeviceContext context { get => currentContext ?? throw new InvalidOperationException("The renderer has no active device context."); set => currentContext = value; }


        public float timeofday = 12.0f;
        public bool controltimeofday = true;
        public bool timerunning = false;
        public float timespeed = 0.5f;//min/sec
        public string weathertype = "";
        public string individualcloudfrag = "contrails";

        private Vector4 currentWindVec = Vector4.Zero;
        private float currentWindTime = 0.0f;


        public bool usedynamiclod = Settings.Default.DynamicLOD; //for ymap view
        public float lodthreshold = 50.0f / (0.1f + (float)Settings.Default.DetailDist); //to match formula for the DetailTrackBar value
        public bool waitforchildrentoload = true;


        public bool controllightdir = false; //if not, use timecycle
        public float lightdirx = 2.25f;//radians // approx. light dir on map satellite view
        public float lightdiry = 0.65f;//radians  - used for manual light placement
        public bool renderskydome = Settings.Default.Skydome;
        public bool renderclouds = true;
        public bool rendermoon = true;


        public Timecycle timecycle = new Timecycle();
        public Weather weather = new Weather();
        public Clouds clouds = new Clouds();



        private ShaderGlobalLights globalLights = new ShaderGlobalLights();
        public bool rendernaturalambientlight = true;
        public bool renderartificialambientlight = true;


        public bool MapViewEnabled = false;
        public float MapViewDetail = 1.0f;


        private UnitQuad? markerquad;
        public bool markerdepthclip = Settings.Default.MarkerDepthClip;


        private RenderLodManager LodManager = new RenderLodManager();
        private int streamingPrefetchCursor;

        private List<YmapEntityDef> renderworldentities = new List<YmapEntityDef>(512); //used when rendering world view.
        private List<RenderableEntity> renderworldrenderables = new List<RenderableEntity>(512);
        private Dictionary<Archetype, Renderable?> ArchetypeRenderables = new Dictionary<Archetype, Renderable?>(256);
        private Dictionary<YmapEntityDef, Renderable?> RequiredParents = new(128);
        private List<YmapEntityDef> RenderEntities = new List<YmapEntityDef>(512);

        public Dictionary<uint, YmapEntityDef> HideEntities = new Dictionary<uint, YmapEntityDef>();//dictionary of entities to hide, for cutscenes to use

        private Dictionary<MetaHash, Ped> ScenarioPeds = new Dictionary<MetaHash, Ped>();//cache for scenario ped models

        public bool ShowScriptedYmaps = true;
        public List<YmapFile> VisibleYmaps = new List<YmapFile>(128);
        public List<YmapEntityDef> VisibleMlos = new List<YmapEntityDef>(64);

        public rage__eLodType renderworldMaxLOD = rage__eLodType.LODTYPES_DEPTH_ORPHANHD;
        public float renderworldLodDistMult = 1.0f;
        public float renderworldDetailDistMult = 1.0f;

        public bool rendertimedents = Settings.Default.ShowTimedEntities;
        public bool rendertimedentsalways = false;
        public bool renderinteriors = true;
        public bool renderproxies = false;
        public bool renderchildents = false;//when rendering single ymap, render root only or not...
        public bool renderentities = true;
        public bool rendergrass = true;
        public bool renderlights = true; //render individual drawable lights
        public bool renderlodlights = true; //render LOD lights from ymaps
        public bool renderdistlodlights = true; //render distant lod lights (coronas)
        public bool rendercars = false;
        public bool renderfragwindows = false; //render selection geometry for window glass data in fragments 

        public bool rendercollisionmeshes = Settings.Default.ShowCollisionMeshes;
        public bool rendercollisionmeshlayerdrawable = true;

        public bool renderskeletons = false;
        private List<RenderSkeletonItem> renderskeletonlist = new List<RenderSkeletonItem>();
        private List<VertexTypePC> skeletonLineVerts = new List<VertexTypePC>();

        public bool renderhdtextures = true;

        public bool swaphemisphere = false;//can be used to get better lighting in model viewers


        public MapSelectionMode SelectionMode = MapSelectionMode.Entity; //to assist in rendering embedded collisions properly...


        public BoundsShaderMode boundsmode = BoundsShaderMode.None;
        public bool renderboundsclip = Settings.Default.BoundsDepthClip;
        public float renderboundsmaxrad = 20000.0f;
        public float renderboundsmaxdist = 10000.0f;
        public List<MapBox> BoundingBoxes = new List<MapBox>();
        public List<MapSphere> BoundingSpheres = new List<MapSphere>();
        public List<MapSphere> HilightSpheres = new List<MapSphere>();
        public List<MapBox> HilightBoxes = new List<MapBox>();
        public List<MapBox> SelectionBoxes = new List<MapBox>();
        public List<MapBox> WhiteBoxes = new List<MapBox>();
        public List<MapSphere> SelectionSpheres = new List<MapSphere>();
        public List<MapSphere> WhiteSpheres = new List<MapSphere>();
        public List<VertexTypePC> SelectionLineVerts = new List<VertexTypePC>();
        public List<VertexTypePC> SelectionTriVerts = new List<VertexTypePC>();


        private YmapEntityDef SelectedCarGenEntity = new YmapEntityDef(); //placeholder entity object for drawing cars

        public rmcDrawable? SelectedDrawable;
        public Dictionary<rmcDrawable, bool> SelectionDrawableDrawFlags = new Dictionary<rmcDrawable, bool>();
        public Dictionary<grmModel, bool> SelectionModelDrawFlags = new Dictionary<grmModel, bool>();
        public Dictionary<grmGeometryQB, bool> SelectionGeometryDrawFlags = new Dictionary<grmGeometryQB, bool>();
        public bool SelectionFlagsTestAll = false; //to test all renderables for draw flags; for model form




        public List<RenderedDrawable> RenderedDrawables = new List<RenderedDrawable>(); //queued here for later hit tests...
        public List<RenderedBoundComposite> RenderedBoundComps = new List<RenderedBoundComposite>();
        public bool RenderedDrawablesListEnable = false; //whether or not to add rendered drawables to the list
        public bool RenderedBoundCompsListEnable = false; //whether or not to add rendered bound comps to the list


        private List<YtdFile> tryGetRenderableSDtxds = new List<YtdFile>();
        private HashSet<MetaHash> tryGetRenderableTxdHashes = new();
        private List<YtdFile> tryGetRenderableHDtxds = new List<YtdFile>();






        public Renderer(DXForm form, GameFileCache cache)
        {
            Form = form;
            gameFileCache = cache;
            if (gameFileCache == null)
            {
                gameFileCache = GameFileCacheFactory.Create();
            }
            renderableCache = new RenderableCache();
            renderableCache.SetUses(IsShownByGpu, IsShownByGpu);

            var s = Settings.Default;
            camera = new Camera(s.CameraSmoothing, s.CameraSensitivity / DpiScale, s.CameraFieldOfView);
            camera.DpiScale = DpiScale;
        }


        //mouse deltas are physical pixels; drag sensitivities are tuned for 96 DPI ones
        public float DpiScale => (Form?.Form.DeviceDpi ?? 96) / 96.0f; //no form in tests

        internal System.Windows.Forms.Form OwnerForm => Form.Form;

        //fixes the clock that drives animation, wind and water, for repeatable captures
        internal void PinClock(double time)
        {
            currentRealTime = time;
            currentWindTime = (float)(time % 200.0);
        }

        //draw order follows streaming order, which decides coplanar surfaces: sort it, for repeatable captures
        internal void SortDrawOrder()
        {
            static IOrderedEnumerable<YmapEntityDef> Sorted(IEnumerable<YmapEntityDef> ents) =>
                ents.OrderBy(e => e.Ymap?.Name, StringComparer.Ordinal).ThenBy(e => e.Index);
            static void SortChildren(YmapEntityDef ent)
            {
                if (ent.LodManagerChildren is not { } children)
                {
                    return;
                }
                ent.LodManagerChildren = new LinkedList<YmapEntityDef>(Sorted(children));
                foreach (var child in children)
                {
                    SortChildren(child);
                }
            }
            var roots = Sorted(LodManager.RootEntities).ToArray();
            LodManager.RootEntities.Clear();
            foreach (var root in roots)
            {
                LodManager.RootEntities.Add(root);
                SortChildren(root);
            }
            LodManager.Tree?.Rebuild(LodManager);
            shaders.RemoveBatches();
        }

        public bool Init()
        {
            return dxman.Init(Form, false);
        }

        public void Start()
        {
            dxman.Start();
        }

        public void DeviceCreated(Device device, int width, int height)
        {
            StartupTimer.Mark("Renderer.DeviceCreated start");
            currentdevice = device;

            StartupTimer.Mark("before ShaderManager");
            CreateShaders(device);
            StartupTimer.Mark("after ShaderManager ctor");
            shaders.OnWindowResize(width, height); //init the buffers

            renderableCache.OnDeviceCreated(device);

            camera.OnWindowResize(width, height); //init the projection stuff


            markerquad = new UnitQuad(device);
            StartupTimer.Mark("Renderer.DeviceCreated end");

        }

        /// <summary>For the world view, before the device is created. The other views draw too little to gain from it.</summary>
        /// <param name="failed">Told the reason if the GPU path cannot be used. Everything is drawn as before then.</param>
        internal void UseGpuScene(Action<string> failed)
        {
            gpuDriven = true;
            gpuSceneFailed = failed;
        }
        private bool gpuDriven;
        private Action<string>? gpuSceneFailed;

        private void CreateShaders(Device device)
        {
            shaders = new ShaderManager(device, dxman) { GpuDriven = gpuDriven };
            shaders.GpuDrivenFailed += reason =>
            {
                gpuDriven = false; //until the view is opened again
                gpuSceneFailed?.Invoke(reason);
            };
        }

        public void DeviceDestroyed()
        {
            shaderManager?.DisposeGpuScene(); //or it would keep track of every model that is unloaded now
            foreach (var quad in oceanQuads) quad.Unload();
            oceanQuads.Clear();
            renderableCache.OnDeviceDestroyed();

            markerquad?.Dispose();

            shaderManager?.Dispose();

            currentdevice = null;
        }

        public void BuffersResized(int width, int height)
        {
            if (shaderManager == null)
            {
                return; //DeviceCreated will use the size at that time
            }
            lock (rendersyncroot)
            {
                camera.OnWindowResize(width, height);
                shaders.OnWindowResize(width, height);
            }
        }

        public void ReloadShaders()
        {
            if (shaderManager != null)
            {
                shaders.Dispose();
            }
            CreateShaders(currentdevice ?? throw new InvalidOperationException("The rendering device has not been created."));
        }


        public void Update(float elapsed, int mouseX, int mouseY)
        {
            framecount++;
            fcelapsed += elapsed;
            if (fcelapsed >= 0.5f)
            {
                fps = framecount * 2;
                framecount = 0;
                fcelapsed -= 0.5f;
            }
            frameSeconds = Math.Min(elapsed, RenderableCache.MaxFrameStep);
            if (elapsed > 0.1f) elapsed = 0.1f;
            currentRealTime += elapsed;
            currentElapsedTime = elapsed;



            UpdateTimeOfDay(elapsed);


            weather.Update(elapsed);

            clouds.Update(elapsed);


            UpdateWindVector(elapsed);

            UpdateGlobalLights();


            camera.SetMousePosition(mouseX, mouseY);

            camera.Update(elapsed);
        }


        private readonly InteriorLighting interiorLighting = new();

        public void BeginRender(DeviceContext ctx)
        {
            context = ctx;
            interiorLighting.Reset();

            dxman.ClearRenderTarget(context);

            shaders.BeginFrame(context, currentRealTime, currentElapsedTime);
            if (shaders.GpuScene != null)
            {
                shaders.GpuScene.RenderProxies = renderproxies;
            }

            shaders.EnsureShaderTextures(gameFileCache, renderableCache);




            SelectionLineVerts.Clear();
            SelectionTriVerts.Clear();
            WhiteBoxes.Clear();
            WhiteSpheres.Clear();
            SelectionBoxes.Clear();
            SelectionSpheres.Clear();
            HilightBoxes.Clear();
            HilightSpheres.Clear();
            BoundingBoxes.Clear();
            BoundingSpheres.Clear();

            RenderedDrawables.Clear();
            RenderedBoundComps.Clear();
            PickedOnGpu = false; //until it does so again

            renderskeletonlist.Clear();

            HideEntities.Clear();
        }

        public void RenderSkyAndClouds()
        {
            RenderSky();

            RenderClouds();

            shaders.ClearDepth(context);
        }

        public void RenderQueued()
        {
            // Start from weather every frame so leaving a room cannot retain its lighting.
            UpdateGlobalLights();
            if (!controllightdir && renderartificialambientlight)
                interiorLighting.Apply(globalLights, weather.CurrentValues, weather.TimecycleMods?.Dict, shaders.hdr);
            shaders.SetGlobalLightParams(globalLights);
            shaders.RenderQueued(context, camera, currentWindVec, timeofday);

            if (!shaders.Upscaling)
            {
                RenderSkeletons();
            }
        }
        /// <summary>For when the view changes to show something else, so the upscaler does not blend it with what was there before.</summary>
        public void ResetUpscaler()
        {
            shaderManager?.ResetUpscaler();
        }
        /// <summary>Ends the part of the frame that is upscaled. Everything drawn after this is at the output resolution.</summary>
        public void UpscaleScene()
        {
            if (shaders.Upscaling)
            {
                shaders.UpscaleScene(context, camera);
                RenderSkeletons();
            }
            FrameBenchmark.GpuLap(context, GpuPhase.Upscale);
        }

        public CodeWalker.World.CutsceneDepthOfField? CutsceneDepthOfField { get; set; }

        public void RenderCutsceneLight(RenderableLight light, Vector3 position, Quaternion rotation)
        {
            if (renderlights && shaders.deferred)
            {
                var instance = new RenderableLightInst { Light = light, EntityPosition = position, EntityRotation = rotation };
                shaders.Enqueue(ref instance);
            }
        }

        public void RenderFinalPass()
        {
            if (shaders.HDR != null)
            {
                shaders.HDR.DepthOfField = CutsceneDepthOfField;
                shaders.HDR.DepthProjection = new Vector2(camera.ProjMatrix.M33, camera.ProjMatrix.M43);
            }
            shaders.RenderFinalPass(context);
        }

        public void EndRender()
        {
            renderableCache.RenderThreadSync();
        }

        public bool ContentThreadProc()
        {
            bool rcItemsPending = renderableCache.ContentThreadProc();

            return rcItemsPending;
        }



        public void SetTimeOfDay(float hour)
        {
            timeofday = hour;
            timecycle.SetTime(timeofday);
        }

        public void SetWeatherType(string name)
        {
            var renderLock = rendersyncroot;
            if (!renderLock.TryEnter(50))
            { return; } //couldn't get a lock...
            try
            {
                weathertype = name;
                weather.SetNextWeather(weathertype);
            }
            finally
            {
                renderLock.Exit();
            }
        }

        public void SetCameraMode(string modestr)
        {
            lock (rendersyncroot)
            {
                switch (modestr)
                {
                    case "Perspective":
                        camera.IsOrthographic = false;
                        MapViewEnabled = false;
                        camera.UpdateProj = true;
                        break;
                    case "Orthographic":
                        camera.IsOrthographic = true;
                        MapViewEnabled = false;
                        break;
                    case "2D Map":
                        camera.IsOrthographic = true;
                        MapViewEnabled = true;
                        break;
                }
                camera.IsMapView = MapViewEnabled;
            }
        }


        public string GetStatusText()
        {
            int rgc = (shaderManager != null) ? shaders.RenderedGeometries : 0;
            int crc = renderableCache.LoadedRenderableCount;
            int ctc = renderableCache.LoadedTextureCount;
            int tcrc = renderableCache.MemCachedRenderableCount;
            int tctc = renderableCache.MemCachedTextureCount;
            long vr = renderableCache.TotalGraphicsMemoryUse + (shaderManager != null ? shaders.TotalGraphicsMemoryUse : 0);
            string vram = TextUtil.GetBytesReadable(vr);
            //StatsLabel.Text = string.Format("Drawn: {0} geom, Loaded: {1}/{5} dr, {2}/{6} tx, Vram: {3}, Fps: {4}", rgc, crc, ctc, vram, fps, tcrc, tctc);
            return string.Format("Drawn: {0} geom, Loaded: {1} dr, {2} tx, Vram: {3}, Fps: {4}", rgc, crc, ctc, vram, fps);
        }



        public void Invalidate(Bounds bounds)
        {
            renderableCache.Invalidate(bounds);
        }
        public void Invalidate(BasePathData path)
        {
            renderableCache.Invalidate(path);
        }
        public void Invalidate(YmapGrassInstanceBatch batch)
        {
            renderableCache.Invalidate(batch);
        }
        public void Invalidate(YmapLODLight lodlight)
        {
            renderableCache.Invalidate(lodlight);
        }


        public void UpdateSelectionDrawFlags(grmModel? model, grmGeometryQB? geom, bool rem)
        {
            lock (rendersyncroot)
            {
                if (model != null)
                {
                    if (rem)
                    {
                        if (SelectionModelDrawFlags.ContainsKey(model))
                        {
                            SelectionModelDrawFlags.Remove(model);
                        }
                    }
                    else
                    {
                        SelectionModelDrawFlags[model] = false;
                    }
                }
                if (geom != null)
                {
                    if (rem)
                    {
                        if (SelectionGeometryDrawFlags.ContainsKey(geom))
                        {
                            SelectionGeometryDrawFlags.Remove(geom);
                        }
                    }
                    else
                    {
                        SelectionGeometryDrawFlags[geom] = false;
                    }
                }
            }
        }



        private void UpdateTimeOfDay(float elapsed)
        {
            if (timerunning)
            {
                float helapsed = elapsed * timespeed / 60.0f;
                timeofday += helapsed;
                while (timeofday >= 24.0f) timeofday -= 24.0f;
                while (timeofday < 0.0f) timeofday += 24.0f;
                timecycle.SetTime(timeofday);
            }
        }

        private void UpdateGlobalLights()
        {
            Vector3 lightdir = Vector3.Zero;//will be updated before each frame from X and Y vars
            Color4 lightdircolour = Color4.White;
            Color4 lightdirambcolour = new Color4(0.5f, 0.5f, 0.5f, 1.0f);
            float directionalAmbientBounce = 0.0f;
            Color4 lightnaturalupcolour = new Color4(0.0f);
            Color4 lightnaturaldowncolour = new Color4(0.0f);
            Color4 lightartificialupcolour = new Color4(0.0f);
            Color4 lightartificialdowncolour = new Color4(0.0f);
            bool hdr = (shaderManager != null) ? shaders.hdr : false;
            float hdrint = 1.0f;
            Vector3 sundir = Vector3.Up;
            Vector3 moondir = Vector3.Down;
            Vector3 moonax = Vector3.UnitZ;

            if (controllightdir)
            {
                globalLights.InteriorAmbientUp = Color4.Black;
                globalLights.InteriorAmbientDown = Color4.Black;
                float cryd = (float)Math.Cos(lightdiry);
                lightdir.X = -(float)Math.Sin(-lightdirx) * cryd;
                lightdir.Y = -(float)Math.Cos(-lightdirx) * cryd;
                lightdir.Z = (float)Math.Sin(lightdiry);
                lightdircolour = Color4.White;
                lightdirambcolour = new Color4(0.5f, 0.5f, 0.5f, 1.0f);
                // Hemisphere fill so faces pointing away from the manual light aren't pitch black.
                // Up applies to every normal, down adds extra for upward-facing normals.
                lightnaturalupcolour = new Color4(0.3f, 0.3f, 0.32f, 0.0f);
                lightnaturaldowncolour = new Color4(0.15f, 0.15f, 0.15f, 0.0f);
                if (hdr && (weather != null) && (weather.Inited))
                {
                    lightdircolour *= weather.CurrentValues.skyHdr;
                    lightdircolour.Alpha = 1.0f;
                    lightdirambcolour *= weather.CurrentValues.skyHdr * 0.35f;
                    lightdirambcolour.Alpha = 1.0f;
                    lightnaturalupcolour *= weather.CurrentValues.skyHdr * 0.35f;
                    lightnaturaldowncolour *= weather.CurrentValues.skyHdr * 0.35f;
                    hdrint = weather.CurrentValues.skyHdr;
                }
                sundir = lightdir;
                moondir = -lightdir;
            }
            else
            {
                var frame = WorldLighting.Evaluate(timecycle, weather.CurrentValues, timeofday, hdr, swaphemisphere);
                globalLights.InteriorAmbientUp = renderartificialambientlight ? frame.InteriorUp : Color4.Black;
                globalLights.InteriorAmbientDown = renderartificialambientlight ? frame.InteriorDown : Color4.Black;
                lightdir = frame.Parameters.LightDir;
                lightdircolour = frame.Parameters.LightDirColour;
                lightdirambcolour = frame.Parameters.LightDirAmbColour;
                directionalAmbientBounce = lightdirambcolour.Alpha;
                lightnaturalupcolour = frame.Parameters.LightNaturalAmbUp;
                lightnaturaldowncolour = frame.Parameters.LightNaturalAmbDown;
                lightartificialupcolour = frame.Parameters.LightArtificialAmbUp;
                lightartificialdowncolour = frame.Parameters.LightArtificialAmbDown;
                sundir = frame.Sun;
                moondir = frame.Moon;
                moonax = frame.MoonAxis;
                hdrint = frame.SkyIntensity;
            }


            globalLights.Weather = weather;
            globalLights.HdrEnabled = hdr;
            globalLights.SpecularEnabled = !MapViewEnabled;//disable specular for map view.
            globalLights.HdrIntensity = Math.Max(hdrint, 1.0f);
            globalLights.CurrentSunDir = sundir;
            globalLights.CurrentMoonDir = moondir;
            globalLights.MoonAxis = moonax;
            globalLights.Params.LightDir = lightdir;
            globalLights.Params.LightDirColour = lightdircolour;
            // RGB already includes timecycle intensity. Preserve the bounce
            // blend separately from the HDR/SDR colour scaling above.
            lightdirambcolour.Alpha = directionalAmbientBounce;
            globalLights.Params.LightDirAmbColour = lightdirambcolour;
            globalLights.Params.LightNaturalAmbUp = rendernaturalambientlight ? lightnaturalupcolour : Color4.Black;
            globalLights.Params.LightNaturalAmbDown = rendernaturalambientlight ? lightnaturaldowncolour : Color4.Black;
            globalLights.Params.LightArtificialAmbUp = renderartificialambientlight ? lightartificialupcolour : Color4.Black;
            globalLights.Params.LightArtificialAmbDown = renderartificialambientlight ? lightartificialdowncolour : Color4.Black;




            if (shaderManager != null)
            {
                shaders.SetGlobalLightParams(globalLights);
            }

        }

        private void UpdateWindVector(float elapsed)
        {
            //wind still needs a lot of work.
            //currently just feed the wind vector with small oscillations...
            currentWindTime += elapsed;
            if (currentWindTime >= 200.0f) currentWindTime -= 200.0f;

            float dirval = (float)(currentWindTime * 0.01 * Math.PI);
            float dirval1 = (float)Math.Sin(currentWindTime * 0.100 * Math.PI) * 0.3f;
            float dirval2 = (float)(currentWindTime * 0.333 * Math.PI);
            float dirval3 = (float)(currentWindTime * 0.5 * Math.PI);
            float dirval4 = (float)Math.Sin(currentWindTime * 0.223 * Math.PI) * 0.4f;
            float dirval5 = (float)Math.Sin(currentWindTime * 0.4 * Math.PI) * 5.5f;

            currentWindVec.Z = (float)Math.Sin(dirval) * dirval1 + (float)Math.Cos(dirval2) * dirval4;
            currentWindVec.W = (float)Math.Cos(dirval) * dirval5 + (float)Math.Sin(dirval3) * dirval4;

            float strval = (float)(currentWindTime * 0.1 * Math.PI);
            float strval2 = (float)(currentWindTime * 0.825 * Math.PI);
            float strval3 = (float)(currentWindTime * 0.333 * Math.PI);
            float strval4 = (float)(currentWindTime * 0.666 * Math.PI);
            float strbase = 0.1f * ((float)Math.Sin(strval * 0.5));
            float strbase2 = 0.02f * ((float)Math.Sin(strval2 * 0.1));

            currentWindVec.X = (float)Math.Sin(strval) * strbase + ((float)Math.Cos(strval3) * strbase2);
            currentWindVec.Y = (float)Math.Cos(strval2) * strbase + ((float)Math.Sin(strval4 - strval3) * strbase2);
        }







        public void RenderMarkers(List<MapMarker> batch)
        {

            shaders.SetRasterizerMode(context, RasterizerMode.SolidDblSided); //hmm they are backwards
            shaders.SetDepthStencilMode(context, markerdepthclip ? DepthStencilMode.Enabled : DepthStencilMode.DisableAll);
            shaders.SetDefaultBlendState(context);

            var shader = shaders.Marker;
            shader.SetShader(context);
            shader.SetInputLayout(context, VertexType.Default);
            shader.SetSceneVars(context, camera, null, globalLights);

            foreach (var marker in batch)
            {
                if (marker.Icon is not { TexView: { } textureView } icon) continue;
                Vector2 texs = new Vector2(icon.TexWidth, icon.TexHeight);
                float pixel = marker.Distance * camera.DpiScale;
                Vector2 size = texs * pixel;
                Vector2 offset = (new Vector2(texs.X, -texs.Y) - new Vector2(icon.Center.X, -icon.Center.Y) * 2.0f) * pixel;
                shader.SetMarkerVars(context, marker.CamRelPos, size, offset);
                shader.SetTexture(context, textureView);
                markerquad?.Draw(context);
            }

            shader.UnbindResources(context);

        }



        //the clickable area of a marker drawn above; dx and dy are render pixels from its position
        public static bool IsOnMarker(MapIcon icon, float dx, float dy, float dpiScale)
        {
            float mcx = icon.Center.X * dpiScale;
            float mcy = icon.Center.Y * dpiScale;
            return (dx >= -mcx && dx <= mcx) && (dy <= 0.0f && dy >= -mcy);
        }



        public void RenderTransformWidget(TransformWidget widget)
        {
            var dsmode = DepthStencilMode.Enabled;
            if (widget.Mode == WidgetMode.Rotation)
            {
                dsmode = DepthStencilMode.DisableAll;
            }

            shaders.SetRasterizerMode(context, RasterizerMode.SolidDblSided);
            shaders.SetDepthStencilMode(context, dsmode);
            shaders.SetDefaultBlendState(context);
            shaders.ClearDepth(context, false);

            var shader = shaders.Widgets;

            widget.Render(context, camera, shader);
        }




        public void RenderSelectionEntityPivot(YmapEntityDef ent)
        {
            uint cred = (uint)new Color4(1.0f, 0.0f, 0.0f, 1.0f).ToRgba();
            uint cgrn = (uint)new Color4(0.0f, 1.0f, 0.0f, 1.0f).ToRgba();
            uint cblu = (uint)new Color4(0.0f, 0.0f, 1.0f, 1.0f).ToRgba();

            var pos = ent.WidgetPosition;
            var ori = ent.WidgetOrientation;

            float pxsize = 120.0f * camera.DpiScale;
            float sssize = pxsize / camera.Height;
            float dist = (pos - camera.Position).Length();
            float size = sssize * dist;
            if (camera.IsMapView || camera.IsOrthographic)
            {
                size = sssize * camera.OrthographicSize;
            }
            float rad = size * 0.066f;

            RenderSelectionArrowOutline(pos, Vector3.UnitX, Vector3.UnitY, ori, size, rad, cred);
            RenderSelectionArrowOutline(pos, Vector3.UnitY, Vector3.UnitX, ori, size, rad, cgrn);
            RenderSelectionArrowOutline(pos, Vector3.UnitZ, Vector3.UnitY, ori, size, rad, cblu);

        }

        public void RenderBrushRadiusOutline(Vector3 position, Vector3 dir, Vector3 up, float radius, uint col)
        {
            const int Reso = 36;
            const float MaxDeg = 360f;
            const float DegToRad = 0.0174533f;
            const float Ang = DegToRad * MaxDeg / Reso;

            var axis = Vector3.Cross(dir, up);
            var c = new VertexTypePC[Reso];

            for (var i = 0; i < Reso; i++)
            {
                var rDir = Quaternion.RotationAxis(dir, i * Ang).Multiply(axis);
                c[i].Position = position + (rDir * radius);
                c[i].Colour = col;
            }

            for (var i = 0; i < c.Length; i++)
            {
                SelectionLineVerts.Add(c[i]);
                SelectionLineVerts.Add(c[(i + 1) % c.Length]);
            }

            SelectionLineVerts.Add(new VertexTypePC{Colour = col, Position = position});
            SelectionLineVerts.Add(new VertexTypePC { Colour = col, Position = position + dir * 2f});
        }

        public void RenderEntityOutline(Renderable? renderable, Vector3 camrel, Quaternion orientation, Vector3 scale, Vector4 outlineColour, int outlineWidth = 3)
        {
            if (renderable == null || shaderManager?.Outline == null) return;
            int width = (int)Math.Round(outlineWidth * camera.DpiScale, MidpointRounding.AwayFromZero); //the shader stops at 8
            shaders.Outline.RenderOutline(context, camera, shaders, renderable, camrel, orientation, scale, outlineColour, width);
        }

        public void RenderMouseHit(BoundsShaderMode mode, ref Vector3 camrel, ref Vector3 bbmin, ref Vector3 bbmax, ref Vector3 scale, ref Quaternion ori, float bsphrad)
        {
            if (mode == BoundsShaderMode.Box)
            {
                var wbox = new MapBox();
                wbox.CamRelPos = camrel;
                wbox.BBMin = bbmin;
                wbox.BBMax = bbmax;
                wbox.Scale = scale;
                wbox.Orientation = ori;
                WhiteBoxes.Add(wbox);
            }
            else if (mode == BoundsShaderMode.Sphere)
            {
                var wsph = new MapSphere();
                wsph.CamRelPos = camrel;
                wsph.Radius = bsphrad;
                WhiteSpheres.Add(wsph);
            }
        }

        public void RenderSelectionArrowOutline(Vector3 pos, Vector3 dir, Vector3 up, Quaternion ori, float len, float rad, uint colour)
        {
            Vector3 ax = Vector3.Cross(dir, up);
            Vector3 sx = ax * rad;
            Vector3 sy = up * rad;
            Vector3 sz = dir * len;
            VertexTypePC[] c = new VertexTypePC[8];
            Vector3 d0 = -sx - sy;
            Vector3 d1 = -sx + sy;
            Vector3 d2 = +sx - sy;
            Vector3 d3 = +sx + sy;
            c[0].Position = d0;
            c[1].Position = d1;
            c[2].Position = d2;
            c[3].Position = d3;
            c[4].Position = d0 + sz;
            c[5].Position = d1 + sz;
            c[6].Position = d2 + sz;
            c[7].Position = d3 + sz;
            for (int i = 0; i < 8; i++)
            {
                c[i].Colour = colour;
                c[i].Position = pos + ori.Multiply(c[i].Position);
            }

            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[1]);
            SelectionLineVerts.Add(c[1]);
            SelectionLineVerts.Add(c[3]);
            SelectionLineVerts.Add(c[3]);
            SelectionLineVerts.Add(c[2]);
            SelectionLineVerts.Add(c[2]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[7]);
            SelectionLineVerts.Add(c[7]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[1]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[2]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[3]);
            SelectionLineVerts.Add(c[7]);

            c[0].Position = pos + ori.Multiply(dir * (len + rad * 5.0f));
            c[4].Position += ori.Multiply(d0);
            c[5].Position += ori.Multiply(d1);
            c[6].Position += ori.Multiply(d2);
            c[7].Position += ori.Multiply(d3);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[7]);
            SelectionLineVerts.Add(c[7]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[4]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[5]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[6]);
            SelectionLineVerts.Add(c[0]);
            SelectionLineVerts.Add(c[7]);


        }

        public void RenderSelectionCircle(Vector3 position, float radius, uint col)
        {
            const int Reso = 36;
            const float MaxDeg = 360f;
            const float DegToRad = 0.0174533f;
            const float Ang = DegToRad * MaxDeg / Reso;

            var dir = Vector3.Normalize(position - camera.Position);
            var up = Vector3.Normalize(dir.GetPerpVec());
            var axis = Vector3.Cross(dir, up);
            var c = new VertexTypePC[Reso];

            for (var i = 0; i < Reso; i++)
            {
                var rDir = Quaternion.RotationAxis(dir, i * Ang).Multiply(axis);
                c[i].Position = position + (rDir * radius);
                c[i].Colour = col;
            }

            for (var i = 0; i < c.Length; i++)
            {
                SelectionLineVerts.Add(c[i]);
                SelectionLineVerts.Add(c[(i + 1) % c.Length]);
            }
        }

        public void RenderSelectionCircle(Vector3 position, Vector3 ax, Vector3 ay, float radius, uint col)
        {
            const int Reso = 36;
            const float MaxDeg = 360f;
            const float DegToRad = 0.0174533f;
            const float Ang = DegToRad * MaxDeg / Reso;

            var c = new VertexTypePC[Reso];

            for (var i = 0; i < Reso; i++)
            {
                var a = i * Ang;
                var x = (float)Math.Sin(a);
                var y = (float)Math.Cos(a);
                c[i].Position = position + (ax * (x * radius)) + (ay * (y * radius));
                c[i].Colour = col;
            }

            for (var i = 0; i < c.Length; i++)
            {
                SelectionLineVerts.Add(c[i]);
                SelectionLineVerts.Add(c[(i + 1) % c.Length]);
            }
        }

        public void RenderSelectionArc(Vector3 position, Vector3 ax, Vector3 ay, float radius, float angle, uint col)
        {
            int res = (int)(angle * 0.1f);
            const float DegToRad = 0.0174533f;
            float ang = DegToRad * angle / res;

            var c = new VertexTypePC[res+1];

            for (var i = 0; i <= res; i++)
            {
                var a = i * ang;
                var x = (float)Math.Sin(a);
                var y = (float)Math.Cos(a);
                c[i].Position = position + (ax * (x * radius)) + (ay * (y * radius));
                c[i].Colour = col;
            }

            for (var i = 1; i < c.Length; i++)
            {
                SelectionLineVerts.Add(c[i-1]);
                SelectionLineVerts.Add(c[i]);
            }
        }

        public void RenderSelectionLine(Vector3 p1, Vector3 p2, uint col)
        {
            SelectionLineVerts.Add(new VertexTypePC() { Position = p1, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p2, Colour = col });
        }

        public void RenderSelectionQuad(Vector3 p1, Vector3 p2, Vector3 p3, Vector3 p4, uint col)
        {
            var v1 = new VertexTypePC() { Position = p1, Colour = col };
            var v2 = new VertexTypePC() { Position = p2, Colour = col };
            var v3 = new VertexTypePC() { Position = p3, Colour = col };
            var v4 = new VertexTypePC() { Position = p4, Colour = col };
            SelectionTriVerts.Add(v1);
            SelectionTriVerts.Add(v2);
            SelectionTriVerts.Add(v3);
            SelectionTriVerts.Add(v3);
            SelectionTriVerts.Add(v4);
            SelectionTriVerts.Add(v1);
        }

        public void RenderSelectionTriangleOutline(Vector3 p1, Vector3 p2, Vector3 p3, uint col)
        {
            SelectionLineVerts.Add(new VertexTypePC() { Position = p1, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p2, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p2, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p3, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p3, Colour = col });
            SelectionLineVerts.Add(new VertexTypePC() { Position = p1, Colour = col });
        }

        public void RenderSelectionCone(Vector3 position, Vector3 ax, Vector3 ay, Vector3 dir, float radius, float height, uint col)
        {
            const int Reso = 36;
            const float MaxDeg = 360f;
            const float DegToRad = 0.0174533f;
            const float Ang = DegToRad * MaxDeg / Reso;

            var c = new VertexTypePC[Reso];
            var p = new VertexTypePC() { Position = position, Colour = col };

            var circpos = position + (dir * height);

            for (var i = 0; i < Reso; i++)
            {
                var a = i * Ang;
                var x = (float)Math.Sin(a);
                var y = (float)Math.Cos(a);
                c[i].Position = circpos + (ax * (x * radius)) + (ay * (y * radius));
                c[i].Colour = col;
            }

            for (var i = 0; i < c.Length; i++)
            {
                SelectionLineVerts.Add(c[i]);
                SelectionLineVerts.Add(c[(i + 1) % c.Length]);
                SelectionLineVerts.Add(c[i]);
                SelectionLineVerts.Add(p);
            }
        }

        public void RenderSelectionCapsule(Vector3 position, Vector3 ax, Vector3 ay, Vector3 dir, float radius, float height, uint col)
        {
            var cp1 = position - (dir * height);
            var cp2 = position + (dir * height);
            var axr = ax * radius;
            var ayr = ay * radius;
            RenderSelectionCircle(cp1, ax, ay, radius, col);
            RenderSelectionCircle(cp2, ax, ay, radius, col);
            RenderSelectionArc(cp1, -dir, ax, radius, 180, col);
            RenderSelectionArc(cp1, -dir, ay, radius, 180, col);
            RenderSelectionArc(cp2, dir, ax, radius, 180, col);
            RenderSelectionArc(cp2, dir, ay, radius, 180, col);
            RenderSelectionLine(cp1 + axr, cp2 + axr, col);
            RenderSelectionLine(cp1 + ayr, cp2 + ayr, col);
            RenderSelectionLine(cp1 - axr, cp2 - axr, col);
            RenderSelectionLine(cp1 - ayr, cp2 - ayr, col);
        }

        public void RenderSelectionBox(Vector3 p1, Vector3 p2, Vector3 a2, Vector3 a3, uint col)
        {
            VertexTypePC v = new VertexTypePC();
            v.Colour = col;
            var c1 = p1 - a2 - a3;
            var c2 = p1 - a2 + a3;
            var c3 = p1 + a2 + a3;
            var c4 = p1 + a2 - a3;
            var c5 = p2 - a2 - a3;
            var c6 = p2 - a2 + a3;
            var c7 = p2 + a2 + a3;
            var c8 = p2 + a2 - a3;
            v.Position = c1; SelectionLineVerts.Add(v);
            v.Position = c2; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c3; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c4; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c1; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c5; SelectionLineVerts.Add(v);
            v.Position = c2; SelectionLineVerts.Add(v);
            v.Position = c6; SelectionLineVerts.Add(v);
            v.Position = c3; SelectionLineVerts.Add(v);
            v.Position = c7; SelectionLineVerts.Add(v);
            v.Position = c4; SelectionLineVerts.Add(v);
            v.Position = c8; SelectionLineVerts.Add(v);
            v.Position = c5; SelectionLineVerts.Add(v);
            v.Position = c6; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c7; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c8; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
            v.Position = c5; SelectionLineVerts.Add(v);
        }

        public void RenderSelectionDrawableLight(CLightAttr light, crBoneData? bone)
        {
            var colblu = (uint)(new Color(0, 0, 255, 255).ToRgba());
            var colwht = (uint)(new Color(255, 255, 255, 255).ToRgba());

            var pos = light.Position;
            var dir = light.Direction;
            var tx = light.Tangent;
            if (bone != null)
            {
                var xform = bone.AnimTransform;
                pos = xform.Multiply(pos);
                dir = xform.MultiplyRot(dir);
                tx = xform.MultiplyRot(tx);
            }
            var ty = Vector3.Normalize(Vector3.Cross(dir, tx));
            var extent = light.Falloff;
            var outerDeg = Math.Clamp(light.ConeOuterAngle, 1.0f, 89.0f); //as CLightSource::SetSpotlight
            var innerAngle = Math.Max(Math.Min(light.ConeInnerAngle, outerDeg - 1.0f), 1.0f) * 0.01745329f;
            var outerAngle = outerDeg * 0.01745329f; //pi/180
            var type = light.Type;
            switch (type)
            {
                case LightType.Point:
                    RenderSelectionCircle(pos, Vector3.UnitX, Vector3.UnitZ, extent, colwht);
                    RenderSelectionCircle(pos, Vector3.UnitX, Vector3.UnitY, extent, colwht);
                    RenderSelectionCircle(pos, Vector3.UnitY, Vector3.UnitZ, extent, colwht);
                    break;
                case LightType.Spot:
                    RenderSelectionCone(pos, tx, ty, dir, (float)Math.Sin(outerAngle) * extent, (float)Math.Cos(outerAngle) * extent, colblu);
                    RenderSelectionCone(pos, tx, ty, dir, (float)Math.Sin(innerAngle) * extent, (float)Math.Cos(innerAngle) * extent, colwht);
                    break;
                case LightType.Capsule:
                    outerAngle = light.Extents.X * 0.5f;
                    RenderSelectionCapsule(pos, tx, ty, dir, extent, outerAngle, colwht);
                    break;
            }
        }

        public void RenderSelectionLodLight(YmapLODLight lodlight)
        {

            var colblu = (uint)(new Color(0, 0, 255, 255).ToRgba());
            var colwht = (uint)(new Color(255, 255, 255, 255).ToRgba());

            var pos = lodlight.Position;
            var dir = lodlight.Direction;
            var tx = lodlight.TangentX;
            var ty = lodlight.TangentY;
            var extent = lodlight.Falloff;
            var innerAngle = lodlight.ConeInnerAngle * 0.012319971f; //pi/255
            var outerAngle = lodlight.ConeOuterAngleOrCapExt * 0.012319971f; //pi/255
            var type = lodlight.Type;
            switch (type)
            {
                case LightType.Point:
                    RenderSelectionCircle(pos, Vector3.UnitX, Vector3.UnitZ, extent, colwht);
                    RenderSelectionCircle(pos, Vector3.UnitX, Vector3.UnitY, extent, colwht);
                    RenderSelectionCircle(pos, Vector3.UnitY, Vector3.UnitZ, extent, colwht);
                    break;
                case LightType.Spot:
                    RenderSelectionCone(pos, tx, ty, dir, (float)Math.Sin(outerAngle)*extent, (float)Math.Cos(outerAngle)*extent, colblu);
                    RenderSelectionCone(pos, tx, ty, dir, (float)Math.Sin(innerAngle)*extent, (float)Math.Cos(innerAngle)*extent, colwht);
                    break;
                case LightType.Capsule:
                    outerAngle = lodlight.ConeOuterAngleOrCapExt * 0.25f;
                    RenderSelectionCapsule(pos, tx, ty, dir, extent, outerAngle, colwht);
                    break;
            }


        }

        public void RenderSelectionNavPoly(YnvPoly poly)
        {
            ////draw poly triangles
            var pcolour = new Color4(1.0f, 1.0f, 1.0f, 0.2f);
            var colourval = (uint)pcolour.ToRgba();
            var ynv = poly.Ynv;
            if (ynv == null) return;
            var ic = poly._RawData.IndexCount;
            var startid = poly._RawData.IndexID;
            var endid = startid + ic;
            var lastid = endid - 1;
            var vc = ynv.Vertices.Count;
            var startind = ynv.Indices[startid];
            VertexTypePC v0 = new VertexTypePC();
            VertexTypePC v1 = new VertexTypePC();
            VertexTypePC v2 = new VertexTypePC();
            v0.Position = ynv.Vertices[startind];
            v0.Colour = colourval;
            v1.Colour = colourval;
            v2.Colour = colourval;
            int tricount = ic - 2;
            for (int t = 0; t < tricount; t++)
            {
                int tid = startid + t;
                int ind1 = ynv.Indices[tid + 1];
                int ind2 = ynv.Indices[tid + 2];
                if ((ind1 >= vc) || (ind2 >= vc))
                { continue; }
                v1.Position = ynv.Vertices[ind1];
                v2.Position = ynv.Vertices[ind2];
                SelectionTriVerts.Add(v0);
                SelectionTriVerts.Add(v1);
                SelectionTriVerts.Add(v2);
                SelectionTriVerts.Add(v0);
                SelectionTriVerts.Add(v2);
                SelectionTriVerts.Add(v1);
            }
        }

        public void RenderSelectionNavPolyOutline(YnvPoly poly, uint colourval)
        {
            //var colourval = (uint)colour.ToRgba();
            var ynv = poly.Ynv;
            if (ynv == null) return;
            var ic = poly._RawData.IndexCount;
            var startid = poly._RawData.IndexID;
            var endid = startid + ic;
            var lastid = endid - 1;
            var vc = ynv.Vertices.Count;
            var startind = ynv.Indices[startid];

            ////draw poly outline
            VertexTypePC v = new VertexTypePC();
            v.Colour = colourval;
            VertexTypePC v0 = new VertexTypePC();
            for (int id = startid; id < endid; id++)
            {
                var ind = ynv.Indices[id];
                if (ind >= vc)
                { continue; }

                v.Position = ynv.Vertices[ind];
                SelectionLineVerts.Add(v);
                if (id == startid)
                {
                    v0 = v;
                }
                else
                {
                    SelectionLineVerts.Add(v);
                }
                if (id == lastid)
                {
                    SelectionLineVerts.Add(v0);
                }
            }


            ////draw poly triangles
            //VertexTypePC v0 = new VertexTypePC();
            //VertexTypePC v1 = new VertexTypePC();
            //VertexTypePC v2 = new VertexTypePC();
            //v0.Position = ynv.Vertices[startind];
            //v0.Colour = colourval;
            //v1.Colour = colourval;
            //v2.Colour = colourval;
            //int tricount = ic - 2;
            //for (int t = 0; t < tricount; t++)
            //{
            //    int tid = startid + t;
            //    int ind1 = ynv.Indices[tid + 1];
            //    int ind2 = ynv.Indices[tid + 2];
            //    if ((ind1 >= vc) || (ind2 >= vc))
            //    { continue; }
            //    v1.Position = ynv.Vertices[ind1];
            //    v2.Position = ynv.Vertices[ind2];
            //    Renderer.SelectionTriVerts.Add(v0);
            //    Renderer.SelectionTriVerts.Add(v1);
            //    Renderer.SelectionTriVerts.Add(v2);
            //    Renderer.SelectionTriVerts.Add(v0);
            //    Renderer.SelectionTriVerts.Add(v2);
            //    Renderer.SelectionTriVerts.Add(v1);
            //}
        }

        public void RenderSelectionCollisionPolyOutline(BoundPolygon poly, uint colourval, YmapEntityDef? entity)
        {
            var bgeom = poly?.Owner;
            if (bgeom == null) return;

            VertexTypePC v = new VertexTypePC();
            v.Colour = colourval;

            var ori = Quaternion.Identity;
            var pos = Vector3.Zero;
            var sca = Vector3.One;
            if (entity != null)
            {
                ori = entity.Orientation;
                pos = entity.Position;
                sca = entity.Scale;
            }

            if (poly is BoundPolygonTriangle ptri)
            {
                var p1 = pos + (ori.Multiply(ptri.Vertex1) * sca);
                var p2 = pos + (ori.Multiply(ptri.Vertex2) * sca);
                var p3 = pos + (ori.Multiply(ptri.Vertex3) * sca);
                v.Position = p1; SelectionLineVerts.Add(v);
                v.Position = p2; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
                v.Position = p3; SelectionLineVerts.Add(v); SelectionLineVerts.Add(v);
                v.Position = p1; SelectionLineVerts.Add(v);
            }
            else if (poly is BoundPolygonSphere psph)
            {
                var p1 = pos + (ori.Multiply(psph.Position) * sca);
                RenderSelectionCircle(p1, psph.Radius * 1.03f, colourval);//enlarge the circle to make it more visible..
            }
            else if (poly is BoundPolygonCapsule pcap)
            {
                var p1 = pos + (ori.Multiply(pcap.Vertex1) * sca);
                var p2 = pos + (ori.Multiply(pcap.Vertex2) * sca);
                var a1 = Vector3.Normalize(p2 - p1);
                var a2 = Vector3.Normalize(a1.GetPerpVec());
                var a3 = Vector3.Normalize(Vector3.Cross(a1, a2));
                a1 *= pcap.Radius;
                a2 *= pcap.Radius;
                a3 *= pcap.Radius;
                RenderSelectionBox(p1 - a1, p2 + a1, a2, a3, colourval);
            }
            else if (poly is BoundPolygonBox pbox)
            {
                var p1 = pos + (ori.Multiply(pbox.Vertex1) * sca);
                var p2 = pos + (ori.Multiply(pbox.Vertex2) * sca);
                var p3 = pos + (ori.Multiply(pbox.Vertex3) * sca);
                var p4 = pos + (ori.Multiply(pbox.Vertex4) * sca);
                var p5 = (p1 + p2) * 0.5f;
                var p6 = (p3 + p4) * 0.5f;
                var a1 = (p6 - p5);
                var a2 = (p3 - (p1 + a1)) * 0.5f;
                var a3 = (p4 - (p1 + a1)) * 0.5f;
                RenderSelectionBox(p5, p6, a2, a3, colourval);
            }
            else if (poly is BoundPolygonCylinder pcyl)
            {
                var p1 = pos + (ori.Multiply(pcyl.Vertex1) * sca);
                var p2 = pos + (ori.Multiply(pcyl.Vertex2) * sca);
                var a1 = Vector3.Normalize(p2 - p1);
                var a2 = Vector3.Normalize(a1.GetPerpVec());
                var a3 = Vector3.Normalize(Vector3.Cross(a1, a2));
                a2 *= pcyl.Radius;
                a3 *= pcyl.Radius;
                RenderSelectionBox(p1, p2, a2, a3, colourval);
            }

        }

        public void RenderSelectionGeometry(MapSelectionMode mode)
        {

            bool clip = true;
            switch (mode)
            {
                case MapSelectionMode.NavMesh:
                case MapSelectionMode.WaterQuad:
                case MapSelectionMode.CalmingQuad:
                case MapSelectionMode.WaveQuad:
                case MapSelectionMode.Audio:
                case MapSelectionMode.MloInstance:
                    clip = false;
                    break;
            }


            shaders.SetDepthStencilMode(context, clip ? DepthStencilMode.Enabled : DepthStencilMode.DisableAll);

            var pshader = shaders.Paths;
            if (SelectionTriVerts.Count > 0)
            {
                pshader.RenderTriangles(context, SelectionTriVerts, camera, shaders.GlobalLights);
            }
            if (SelectionLineVerts.Count > 0)
            {
                pshader.RenderLines(context, SelectionLineVerts, camera, shaders.GlobalLights);
            }




            Vector3 coloursel = new Vector3(0, 1, 0) * globalLights.HdrIntensity * 5.0f;
            Vector3 colourwht = new Vector3(1, 1, 1) * globalLights.HdrIntensity * 10.0f;
            var shader = shaders.Bounds;

            if ((WhiteBoxes.Count > 0) || (SelectionBoxes.Count > 0))
            {
                shader.SetMode(BoundsShaderMode.Box);
                shader.SetShader(context);
                shader.SetInputLayout(context, VertexType.Default);
                shader.SetSceneVars(context, camera, null, globalLights);
                shader.SetColourVars(context, new Vector4(coloursel, 1));
                for (int i = 0; i < SelectionBoxes.Count; i++)
                {
                    MapBox mb = SelectionBoxes[i];
                    shader.SetBoxVars(context, mb.CamRelPos, mb.BBMin, mb.BBMax, mb.Orientation, mb.Scale);
                    shader.DrawBox(context);
                }
                shader.SetColourVars(context, new Vector4(colourwht, 1));
                for (int i = 0; i < WhiteBoxes.Count; i++)
                {
                    MapBox mb = WhiteBoxes[i];
                    shader.SetBoxVars(context, mb.CamRelPos, mb.BBMin, mb.BBMax, mb.Orientation, mb.Scale);
                    shader.DrawBox(context);
                }
                shader.UnbindResources(context);
            }

            if ((WhiteSpheres.Count > 0) || (SelectionSpheres.Count > 0))
            {
                shader.SetMode(BoundsShaderMode.Sphere);
                shader.SetShader(context);
                shader.SetInputLayout(context, VertexType.Default);
                shader.SetSceneVars(context, camera, null, globalLights);
                shader.SetColourVars(context, new Vector4(coloursel, 1));
                for (int i = 0; i < SelectionSpheres.Count; i++)
                {
                    MapSphere ms = SelectionSpheres[i];
                    shader.SetSphereVars(context, ms.CamRelPos, ms.Radius);
                    shader.DrawSphere(context);
                }
                shader.SetColourVars(context, new Vector4(colourwht, 1));
                for (int i = 0; i < WhiteSpheres.Count; i++)
                {
                    MapSphere ms = WhiteSpheres[i];
                    shader.SetSphereVars(context, ms.CamRelPos, ms.Radius);
                    shader.DrawSphere(context);
                }
                shader.UnbindResources(context);
            }


        }


        public void RenderBounds(MapSelectionMode mode)
        {
            //immediately render the entity bounding boxes/spheres - depending on boundsmode

            bool clip = renderboundsclip;

            switch (mode)
            {
                case MapSelectionMode.WaterQuad:
                case MapSelectionMode.CalmingQuad:
                case MapSelectionMode.WaveQuad:
                case MapSelectionMode.MloInstance:
                    clip = false;
                    break;
            }


            Vector3 colour = new Vector3(0, 0, 1) * globalLights.HdrIntensity;
            Vector3 colourhi = new Vector3(0, 1, 1) * globalLights.HdrIntensity;

            shaders.SetDepthStencilMode(context, clip ? DepthStencilMode.Enabled : DepthStencilMode.DisableAll);
            var shader = shaders.Bounds;

            if ((BoundingBoxes.Count > 0) || (HilightBoxes.Count > 0))
            {
                shader.SetMode(BoundsShaderMode.Box);
                shader.SetShader(context);
                shader.SetInputLayout(context, VertexType.Default);
                shader.SetSceneVars(context, camera, null, globalLights);
                shader.SetColourVars(context, new Vector4(colour, 1));

                for (int i = 0; i < BoundingBoxes.Count; i++)
                {
                    MapBox mb = BoundingBoxes[i];
                    shader.SetBoxVars(context, mb.CamRelPos, mb.BBMin, mb.BBMax, mb.Orientation, mb.Scale);
                    shader.DrawBox(context);
                }
                shader.SetColourVars(context, new Vector4(colourhi, 1));
                for (int i = 0; i < HilightBoxes.Count; i++)
                {
                    MapBox mb = HilightBoxes[i];
                    shader.SetBoxVars(context, mb.CamRelPos, mb.BBMin, mb.BBMax, mb.Orientation, mb.Scale);
                    shader.DrawBox(context);
                }
            }

            if ((BoundingSpheres.Count > 0) || (HilightSpheres.Count > 0))
            {
                shader.SetMode(BoundsShaderMode.Sphere);
                shader.SetShader(context);
                shader.SetInputLayout(context, VertexType.Default);
                shader.SetSceneVars(context, camera, null, globalLights);
                shader.SetColourVars(context, new Vector4(colour, 1));

                for (int i = 0; i < BoundingSpheres.Count; i++)
                {
                    MapSphere ms = BoundingSpheres[i];
                    shader.SetSphereVars(context, ms.CamRelPos, ms.Radius);
                    shader.DrawSphere(context);
                }
                shader.SetColourVars(context, new Vector4(colourhi, 1));
                for (int i = 0; i < HilightSpheres.Count; i++)
                {
                    MapSphere ms = HilightSpheres[i];
                    shader.SetSphereVars(context, ms.CamRelPos, ms.Radius);
                    shader.DrawSphere(context);
                }
            }



            shader.UnbindResources(context);
        }








        private void RenderSkeleton(Renderable renderable, YmapEntityDef? entity)
        {
            RenderSkeletonItem item = new RenderSkeletonItem();
            item.Renderable = renderable;
            item.Entity = entity;
            renderskeletonlist.Add(item);
        }

        private void RenderSkeletons()
        {

            skeletonLineVerts.Clear();

            const uint cred = 4278190335;// (uint)new Color4(1.0f, 0.0f, 0.0f, 1.0f).ToRgba();
            const uint cgrn = 4278255360;// (uint)new Color4(0.0f, 1.0f, 0.0f, 1.0f).ToRgba();
            const uint cblu = 4294901760;// (uint)new Color4(0.0f, 0.0f, 1.0f, 1.0f).ToRgba();
            VertexTypePC vr = new VertexTypePC();
            VertexTypePC vg = new VertexTypePC();
            VertexTypePC vb = new VertexTypePC();
            vr.Colour = cred;
            vg.Colour = cgrn;
            vb.Colour = cblu;

            foreach (var item in renderskeletonlist)
            {
                var entity = item.Entity;
                rmcDrawable drawable = item.Renderable.Key;
                crSkeletonData? skeleton = drawable?.SkeletonData;
                if (skeleton == null) continue;

                Vector3 campos = camera.Position - (entity?.Position ?? Vector3.Zero);

                var pinds = skeleton.ParentIndices;
                var bones = skeleton.Bones?.Items;
                if ((pinds == null) || (bones == null)) continue;
                var xforms = skeleton.DefaultTransforms;

                int cnt = Math.Min(pinds.Length, bones.Length);
                for (int i = 0; i < cnt; i++)
                {
                    var pind = pinds[i];
                    var bone = bones[i];
                    var pbone = bone.Parent;

                    if (xforms != null)//how to use xforms? bind pose?
                    {
                        var xform = (i < xforms.Length) ? xforms[i] : Matrix.Identity;
                        var pxform = ((pind >= 0) && (pind < xforms.Length)) ? xforms[pind] : Matrix.Identity;
                    }
                    else
                    {
                    }


                    //draw line from bone's position to parent position...
                    Vector3 lbeg = Vector3.Zero;
                    Vector3 lend = bone.AnimTranslation;// bone.Rotation.Multiply();

                    float starsize = (bone.AnimTransform.TranslationVector-campos).Length() * 0.011f;
                    Vector3[] starverts0 = { Vector3.UnitX * starsize, Vector3.UnitY * starsize, Vector3.UnitZ * starsize };
                    Vector3[] starverts1 = { Vector3.UnitX * -starsize, Vector3.UnitY * -starsize, Vector3.UnitZ * -starsize };
                    for (int j = 0; j < 3; j++) starverts0[j] = bone.AnimTransform.MultiplyW(starverts0[j]);
                    for (int j = 0; j < 3; j++) starverts1[j] = bone.AnimTransform.MultiplyW(starverts1[j]);

                    if (pbone != null)
                    {
                        lbeg = pbone.AnimTransform.MultiplyW(lbeg);
                        lend = pbone.AnimTransform.MultiplyW(lend);
                    }

                    if (entity != null)
                    {
                        lbeg = entity.Position + entity.Orientation.Multiply(lbeg * entity.Scale);
                        lend = entity.Position + entity.Orientation.Multiply(lend * entity.Scale);

                        for (int j = 0; j < 3; j++) starverts0[j] = entity.Position + entity.Orientation.Multiply(starverts0[j] * entity.Scale);
                        for (int j = 0; j < 3; j++) starverts1[j] = entity.Position + entity.Orientation.Multiply(starverts1[j] * entity.Scale);
                    }

                    vr.Position = starverts0[0]; skeletonLineVerts.Add(vr);
                    vr.Position = starverts1[0]; skeletonLineVerts.Add(vr);
                    vg.Position = starverts0[1]; skeletonLineVerts.Add(vg);
                    vg.Position = starverts1[1]; skeletonLineVerts.Add(vg);
                    vb.Position = starverts0[2]; skeletonLineVerts.Add(vb);
                    vb.Position = starverts1[2]; skeletonLineVerts.Add(vb);


                    if (pbone != null) //don't draw the origin to root bone line
                    {
                        vg.Position = lbeg;
                        vb.Position = lend;
                        skeletonLineVerts.Add(vg);
                        skeletonLineVerts.Add(vb);
                    }

                }


            }





            if (skeletonLineVerts.Count > 0)
            {
                RenderLines(skeletonLineVerts, DepthStencilMode.DisableAll);
            }

        }



        public void RenderLines(List<VertexTypePC> linelist, DepthStencilMode dsmode = DepthStencilMode.Enabled)
        {
            shaders.SetDepthStencilMode(context, dsmode);
            shaders.Paths.RenderLines(context, linelist, camera, shaders.GlobalLights);
        }


        private YmapEntityDef? particleModelEntity;
        private readonly List<KeyValuePair<float, ParticleInstance>> particleSortList = new List<KeyValuePair<float, ParticleInstance>>();

        // Enqueues model-type particles (DrawType==1) into the normal drawable pipeline.
        // Must be called BEFORE RenderQueued() so the enqueued drawables get flushed.
        public void RenderParticleModels(ParticleEffectInst? inst)
        {
            if (inst == null) return;

            if (inst.HasModelParticles)
            {
                if (particleModelEntity == null) particleModelEntity = new YmapEntityDef();

                foreach (var em in inst.Emitters)
                {
                    if (!em.Visible) continue;
                    if ((em.DrawMode != ParticleDrawMode.Model) || (em.Drawables == null) || (em.Particles.Count == 0)) continue;

                    foreach (var p in em.Particles)
                    {
                        if ((p.DrawableIndex < 0) || (p.DrawableIndex >= em.Drawables.Length)) continue;
                        var pd = em.Drawables[p.DrawableIndex];
                        var drw = pd?.Drawable;
                        if (drw == null) continue;

                        // ptxd_Model: scale = particle dims / drawable LOD-group bbox size, shrunk near the camera
                        var bbSize = drw.BoundingBoxMax - drw.BoundingBoxMin;
                        var scale = new Vector3(
                            (bbSize.X > 1e-4f) ? (p.ModelScale.X / bbSize.X) : p.ModelScale.X,
                            (bbSize.Y > 1e-4f) ? (p.ModelScale.Y / bbSize.Y) : p.ModelScale.Y,
                            (bbSize.Z > 1e-4f) ? (p.ModelScale.Z / bbSize.Z) : p.ModelScale.Z);
                        float camShrink = em.ModelCameraShrink;
                        if (camShrink > 0f)
                        {
                            float dist = (p.Position - camera.Position).Length();
                            if (dist <= camShrink) scale *= dist / camShrink;
                        }

                        particleModelEntity.SetPosition(p.Position);
                        particleModelEntity.SetOrientation(Quaternion.RotationYawPitchRoll(p.ModelYaw, p.ModelPitch, p.Rotation));
                        particleModelEntity.SetScale(scale);

                        RenderDrawable(drw, null, particleModelEntity);
                    }
                }
            }

            // recurse into EffectSpawner child effects
            foreach (var ch in inst.ChildEffects) RenderParticleModels(ch);
        }

        // Diagnostic counters for the particle preview (populated by RenderParticleEffect each frame).
        public string ParticleRenderStats = string.Empty;

        // Preview-only scale for big additive "glow" light sprites (em.IsGlow). They're meant to glow over a lit
        // scene; on the editor's black backdrop they show as a frame-filling disc. 1 = full, 0 = hidden.
        public float ParticleGlowScale = 1.0f;

        // Renders sprite-type particles (camera-facing billboards). Call AFTER RenderQueued().
        public void RenderParticleEffect(ParticleEffectInst? inst)
        {
            if (inst == null) return;
            var ps = shaders.Particles;
            if (ps == null) { ParticleRenderStats = "no particle shader"; return; }

            int stEmitters = 0, stSprite = 0, stTexNull = 0, stTexUnloaded = 0, stDrawn = 0;

            bool shaderSet = false;
            foreach (var em in inst.Emitters)
            {
                stEmitters++;
                if (!em.Visible) continue;
                if (em.DrawMode != ParticleDrawMode.Sprite) continue;
                stSprite++;
                if (em.Particles.Count == 0) continue;
                if (em.SpriteTexture == null) { stTexNull++; continue; }

                var rt = renderableCache.GetRenderableTexture(em.SpriteTexture);
                if ((rt == null) || (!rt.IsLoaded) || (rt.ShaderResourceView == null)) { stTexUnloaded++; continue; }
                stDrawn++;

                if (!shaderSet)
                {
                    ps.SetShader(context);
                    ps.SetSceneVars(context, shaders.GetSceneCamera(camera), null, globalLights);
                    shaders.SetRasterizerMode(context, RasterizerMode.SolidDblSided);
                    shaders.SetDepthStencilMode(context, DepthStencilMode.DisableWrite);
                    shaderSet = true;
                }

                switch (em.BlendMode)
                {
                    // Pure additive: with HDR on, the contribution accumulates in the float scene buffer past 1.0
                    // and the PostProcessor's bloom + tonemap compress it - bright saturated core without a hard
                    // white-disc clip. (The old screen-blend hack was only needed in the no-HDR path.)
                    case ParticleBlendMode.Additive: shaders.SetAddBlendState(context); break;
                    case ParticleBlendMode.Composite: shaders.SetCompositeBlendState(context); break;
                    default: shaders.SetDefaultBlendState(context); break;
                }

                ps.Instances.Clear();
                var campos = camera.Position;

                if (em.BlendMode == ParticleBlendMode.Additive)
                {
                    // order-independent: no sort needed. Glow light-sprites are scaled (preview backdrop is black,
                    // so they'd otherwise read as a frame-filling disc instead of glowing over a lit scene).
                    float glow = em.IsGlow ? ParticleGlowScale : 1.0f;
                    foreach (var p in em.Particles)
                    {
                        var pi = ToInstance(p, em, campos);
                        if (glow != 1.0f) pi.Colour = new Vector4(pi.Colour.X * glow, pi.Colour.Y * glow, pi.Colour.Z * glow, pi.Colour.W * glow);
                        if (!ps.Instances.Add(pi)) break;
                    }
                }
                else
                {
                    // alpha/composite: sort back-to-front for correct blending
                    particleSortList.Clear();
                    foreach (var p in em.Particles)
                    {
                        float d = (p.Position - campos).LengthSquared();
                        particleSortList.Add(new KeyValuePair<float, ParticleInstance>(d, ToInstance(p, em, campos)));
                    }
                    particleSortList.Sort((a, b) => b.Key.CompareTo(a.Key));
                    foreach (var kvp in particleSortList)
                    {
                        if (!ps.Instances.Add(kvp.Value)) break;
                    }
                }

                ps.RenderBatch(context, rt.ShaderResourceView);
            }

            if (shaderSet)
            {
                ps.UnbindResources(context);
                shaders.SetDefaultBlendState(context);
                shaders.SetDepthStencilMode(context, DepthStencilMode.Enabled);
                shaders.SetRasterizerMode(context, RasterizerMode.Solid);
            }

            ParticleRenderStats = $"em:{stEmitters} sprite:{stSprite} texNull:{stTexNull} texUnloaded:{stTexUnloaded} drawn:{stDrawn}";

            // recurse into EffectSpawner child effects (each re-sets its own shader/blend state)
            foreach (var ch in inst.ChildEffects) RenderParticleEffect(ch);
        }

        // Sprite orientation, ported from rmptfx ptxDrawInterface::BatchSprite (non screen-space path).
        private static ParticleInstance ToInstance(in Particle p, ParticleEmitterInst em, Vector3 campos)
        {
            const float dotShrinkStart = 0.999990f;
            const float dotShrinkStop = 0.999995f;
            var upWld = Vector3.UnitY; //drawInstParams.vUpWld
            int mode = em.SpriteAlignmentMode;

            Vector3 right = Vector3.UnitX;
            Vector3 up = Vector3.UnitZ;
            float shrink = 1f;
            var viewAxis = Vector3.Normalize(campos - p.Position);

            if (mode != 0) //directional: velocity / world / effect / emitter
            {
                bool upIsVel = p.Velocity.LengthSquared() > 1e-12f;
                up = upIsVel ? Vector3.Normalize(p.Velocity) : upWld;

                if (mode >= 2) //align to axis: the sprite normal points along the axis
                {
                    var axis = em.SpriteAlignAxis;
                    if (Vector3.Dot(axis, up) < dotShrinkStop)
                    {
                        right = Vector3.Normalize(Vector3.Cross(up, axis));
                        up = Vector3.Normalize(Vector3.Cross(axis, right));
                    }
                    else
                    {
                        up = upWld; //try world up if velocity didn't work
                        if (upIsVel && (Vector3.Dot(axis, up) < dotShrinkStop))
                        {
                            right = Vector3.Normalize(Vector3.Cross(up, axis));
                            up = Vector3.Normalize(Vector3.Cross(axis, right));
                        }
                        else
                        {
                            right = Vector3.UnitX;
                            up = Vector3.UnitY;
                        }
                    }
                }
                else //velocity: stretch along velocity, face the camera as best it can
                {
                    float dot = Vector3.Dot(viewAxis, up);
                    if (dot < dotShrinkStop)
                    {
                        right = Vector3.Normalize(Vector3.Cross(up, viewAxis));
                        var camRightRel = Vector3.Normalize(Vector3.Cross(viewAxis, Vector3.UnitZ));
                        if (Vector3.Dot(up, camRightRel) < 0f) right = -right; //keep the sprite upright
                        if (dot > dotShrinkStart) shrink = 1f - ((dot - dotShrinkStart) / (dotShrinkStop - dotShrinkStart));
                    }
                    else
                    {
                        shrink = 0f; //velocity points at the camera - zero size
                    }
                }
            }
            else //camera: face the camera position (not the view plane), world Z up
            {
                if (Vector3.Dot(viewAxis, up) < dotShrinkStop)
                {
                    right = Vector3.Normalize(Vector3.Cross(up, viewAxis));
                    up = Vector3.Normalize(Vector3.Cross(viewAxis, right));
                }
                else
                {
                    right = Vector3.UnitX;
                    up = Vector3.UnitY;
                }
            }

            // apply the sprite rotation
            float c = (float)Math.Cos(p.Rotation), s = (float)Math.Sin(p.Rotation);
            var rightRot = right * c - up * s;
            var upRot = up * c + right * s;

            var uv = p.UVRect;
            if (p.FlipU) uv = new Vector4(uv.Z, uv.Y, uv.X, uv.W);
            if (p.FlipV) uv = new Vector4(uv.X, uv.W, uv.Z, uv.Y);

            return new ParticleInstance()
            {
                Position = p.Position,
                Right = rightRot * (p.Size.X * shrink),
                Up = upRot * (p.Size.Y * shrink),
                UVRect = uv,
                Colour = p.Colour,
            };
        }






        private void RenderSky()
        {
            if (MapViewEnabled) return;
            if (!renderskydome) return;
            if (!weather.Inited) return;

            var shader = shaders.Skydome;
            shader.UpdateSkyLocals(weather, globalLights);




            rmcDrawable? skydomeydr = null;
            var skydomeydd = gameFileCache.GetYdd(2640562617); //skydome hash
            if ((skydomeydd != null) && (skydomeydd.Loaded) && (skydomeydd.Dict != null))
            {
                foreach (var v in skydomeydd.Dict.Values) { skydomeydr = v; break; } //avoid LINQ boxing via FirstOrDefault
            }

            Texture? starfield = null;
            Texture? moon = null;
            var skydomeytd = gameFileCache.GetYtd(2640562617); //skydome hash
            if ((skydomeytd != null) && (skydomeytd.Loaded) && (skydomeytd.TextureDict != null) && (skydomeytd.TextureDict.Dict != null))
            {
                skydomeytd.TextureDict.Dict.TryGetValue(1064311147, out starfield); //starfield hash

                if (rendermoon)
                {
                    skydomeytd.TextureDict.Dict.TryGetValue(234339206, out moon); //moon-new hash
                }
            }

            Renderable? sdrnd = null;
            if (skydomeydr != null)
            {
                sdrnd = renderableCache.GetRenderable(skydomeydr);
            }

            RenderableTexture? sftex = null;
            if (starfield != null)
            {
                sftex = renderableCache.GetRenderableTexture(starfield);
            }

            RenderableTexture? moontex = null;
            if (moon != null)
            {
                moontex = renderableCache.GetRenderableTexture(moon);
            }

            if ((skydomeydr != null) && (sdrnd != null) && (sdrnd.IsLoaded) && (sftex != null) && (sftex.IsLoaded))
            {
                shaders.SetDepthStencilMode(context, DepthStencilMode.DisableAll);
                shaders.SetRasterizerMode(context, RasterizerMode.Solid);

                RenderableInst rinst = new RenderableInst();
                rinst.Position = Vector3.Zero;
                rinst.CamRel = Vector3.Zero;
                rinst.Distance = 0.0f;
                rinst.BBMin = skydomeydr.BoundingBoxMin;
                rinst.BBMax = skydomeydr.BoundingBoxMax;
                rinst.BSCenter = Vector3.Zero;
                rinst.Radius = skydomeydr.CullSphereRadius;
                rinst.Orientation = Quaternion.Identity;
                rinst.Scale = Vector3.One;
                rinst.TintPaletteIndex = 0;
                rinst.CastShadow = false;
                rinst.Renderable = sdrnd;
                shader.SetShader(context);
                shader.SetInputLayout(context, VertexType.PTT);
                shader.SetSceneVars(context, shaders.GetSceneCamera(camera), null, globalLights);
                shader.SetEntityVars(context, ref rinst);

                RenderableModel? rmod = ((sdrnd.HDModels != null) && (sdrnd.HDModels.Length > 0)) ? sdrnd.HDModels[0] : null;
                RenderableGeometry? rgeom = ((rmod != null) && (rmod.Geometries != null) && (rmod.Geometries.Length > 0)) ? rmod.Geometries[0] : null;

                if ((rmod != null) && (rgeom != null) && (rgeom.VertexType == VertexType.PTT))
                {
                    shader.SetModelVars(context, rmod);
                    shader.SetTextures(context, sftex);

                    rgeom.Render(context);
                }

                //shaders.SetRasterizerMode(context, RasterizerMode.SolidDblSided);
                //shaders.SetDepthStencilMode(context, DepthStencilMode.Enabled);
                shader.RenderSun(context, shaders.GetSceneCamera(camera), weather, globalLights);


                if ((rendermoon) && (moontex != null) && (moontex.IsLoaded))
                {
                    shader.RenderMoon(context, shaders.GetSceneCamera(camera), weather, globalLights, moontex);
                }



                shader.UnbindResources(context);
            }

        }

        private void RenderClouds()
        {
            if (MapViewEnabled) return;
            if (!renderclouds) return;
            if (!renderskydome) return;
            if (!weather.Inited) return;
            if (!clouds.Inited) return;


            var shader = shaders.Clouds;

            shaders.SetDepthStencilMode(context, DepthStencilMode.DisableAll);
            shaders.SetRasterizerMode(context, RasterizerMode.Solid);
            shaders.SetDefaultBlendState(context);
            //shaders.SetAlphaBlendState(context);

            shader.SetShader(context);
            shader.UpdateCloudsLocals(clouds, globalLights);
            shader.SetSceneVars(context, shaders.GetSceneCamera(camera), null, globalLights);

            var vtype = (VertexType)0;

            if (!string.IsNullOrEmpty(individualcloudfrag))
            {
                //render one cloud fragment.

                var frag = clouds.HatManager?.FindFrag(individualcloudfrag);
                if (frag == null) return;

                for (int i = 0; i < frag.Layers.Length; i++)
                {
                    CloudHatFragLayer layer = frag.Layers[i];
                    uint dhash = JenkHash.GenHashLowerInvariant(layer.Filename);
                    var arch = gameFileCache.GetArchetype(dhash);
                    if (arch == null)
                    { continue; }

                    if (Math.Max(camera.Position.Z, 0.0f) < layer.HeightTigger) continue;

                    var drw = gameFileCache.TryGetDrawable(arch);
                    var rnd = TryGetRenderable(arch, drw);

                    if ((rnd == null) || (rnd.IsLoaded == false) || (rnd.AllTexturesLoaded == false))
                    { continue; }


                    RenderableInst rinst = new RenderableInst();
                    rinst.Position = frag.Position;// Vector3.Zero;
                    rinst.CamRel = Vector3.Zero;// - camera.Position;
                    rinst.Distance = rinst.CamRel.Length();
                    rinst.BBMin = arch.BBMin;
                    rinst.BBMax = arch.BBMax;
                    rinst.BSCenter = frag.Position;
                    rinst.Radius = arch.BSRadius;
                    rinst.Orientation = Quaternion.Identity;
                    rinst.Scale = frag.Scale;// Vector3.One;
                    rinst.TintPaletteIndex = 0;
                    rinst.CastShadow = false;
                    rinst.Renderable = rnd;

                    shader.SetEntityVars(context, ref rinst);


                    for (int mi = 0; mi < rnd.HDModels.Length; mi++)
                    {
                        var model = rnd.HDModels[mi];

                        for (int gi = 0; gi < model.Geometries.Length; gi++)
                        {
                            var geom = model.Geometries[gi];

                            if (geom.VertexType != vtype)
                            {
                                vtype = geom.VertexType;
                                shader.SetInputLayout(context, vtype);
                            }

                            shader.SetGeomVars(context, geom);

                            geom.Render(context);
                        }
                    }

                }


            }



        }



        private readonly List<RenderableWaterQuad> oceanQuads = new();
        private readonly List<BoundingBox> oceanPatches = new();

        public void RenderOcean(BoundingBox[] waterBounds)
        {
            if (currentdevice == null) return;
            Ocean.GetPatches(camera, waterBounds, oceanPatches);
            while (oceanQuads.Count < oceanPatches.Count)
            {
                var quad = new RenderableWaterQuad();
                quad.Init(new WaterQuad { maxX = 1, maxY = 1, z = 0, a1 = 26, a2 = 26, a3 = 26, a4 = 26 });
                quad.Load(currentdevice);
                oceanQuads.Add(quad);
            }
            for (int i = 0; i < oceanPatches.Count; i++)
            {
                var patch = oceanPatches[i];
                var size = patch.Maximum - patch.Minimum;
                if (size.X <= 0 || size.Y <= 0) continue;
                var quad = oceanQuads[i];
                quad.CamRel = patch.Minimum - camera.Position;
                quad.Scale = new Vector3(size.X, size.Y, 1);
                shaders.Enqueue(quad);
            }
        }

        public void RenderWaterQuads(List<WaterQuad> waterquads)
        {
            foreach (var quad in waterquads)
            {
                RenderableWaterQuad rquad = renderableCache.GetRenderableWaterQuad(quad);
                if ((rquad != null) && (rquad.IsLoaded))
                {
                    rquad.CamRel = -camera.Position;
                    shaders.Enqueue(rquad);
                }
            }
        }

        public void RenderPaths(List<YndFile> ynds)
        {
            foreach (var ynd in ynds)
            {
                RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(ynd);
                if ((rnd != null) && (rnd.IsLoaded))
                {
                    shaders.Enqueue(rnd);
                }
            }
        }

        public void RenderTrainTracks(List<TrainTrack> tracks)
        {
            foreach (var track in tracks)
            {
                RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(track);
                if ((rnd != null) && (rnd.IsLoaded))
                {
                    shaders.Enqueue(rnd);
                }
            }
        }

        public void RenderNavMeshes(List<YnvFile> ynvs)
        {
            foreach (var ynv in ynvs)
            {
                RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(ynv);
                if ((rnd != null) && (rnd.IsLoaded))
                {
                    shaders.Enqueue(rnd);
                }
            }
        }

        public void RenderNavMesh(YnvFile ynv)
        {
            RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(ynv);
            if ((rnd != null) && (rnd.IsLoaded))
            {
                shaders.Enqueue(rnd);
            }
        }

        public void RenderBasePath(BasePathData basepath)
        {
            RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(basepath);
            if ((rnd != null) && (rnd.IsLoaded))
            {
                shaders.Enqueue(rnd);
            }
        }

        public void RenderScenarios(List<YmtFile> ymts)
        {
            foreach (var scenario in ymts)
            {
                if (scenario.ScenarioRegion is not { } region) continue;
                RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(region);
                if ((rnd != null) && (rnd.IsLoaded))
                {
                    shaders.Enqueue(rnd);
                }
            }
        }

        public void RenderPopZones(PopZones zones)
        {
            RenderablePathBatch rnd = renderableCache.GetRenderablePathBatch(zones);
            if ((rnd != null) && (rnd.IsLoaded))
            {
                shaders.Enqueue(rnd);
            }
        }






        //entities to touch this frame, so a full rotation takes about 0.4 of the cache time at most
        public static int PrefetchRequestCount(int count, double frameSeconds, double cacheTime)
        {
            int minimum = Math.Min(32, count);
            if (cacheTime <= 0)
            {
                return minimum;
            }
            double needed = Math.Ceiling(count * frameSeconds / (0.4 * cacheTime));
            return (int)Math.Clamp(needed, minimum, count);
        }

        public void RenderWorld(Dictionary<MetaHash, YmapFile> renderworldVisibleYmapDict, IEnumerable<Entity>? spaceEnts)
        {
            renderworldentities.Clear();
            renderworldrenderables.Clear();
            VisibleYmaps.Clear();
            VisibleMlos.Clear();
            ArchetypeRenderables.Clear();
            RequiredParents.Clear();
            RenderEntities.Clear();
            entitiesOutOfView.Clear();
            parentPlaces.Clear();
            entityInView = false;

            foreach (var ymap in renderworldVisibleYmapDict.Values)
            {
                if (!RenderWorldYmapIsVisible(ymap)) continue;
                VisibleYmaps.Add(ymap);
            }
            RenderWorldAdjustMapViewCamera();
            FrameBenchmark.Lap(FramePhase.VisibleYmaps);


            LodManager.MaxLOD = renderworldMaxLOD;
            LodManager.LodDistMult = renderworldDetailDistMult;
            LodManager.MapViewEnabled = MapViewEnabled;
            LodManager.MapViewDist = camera.OrthographicSize / MapViewDetail;
            LodManager.ShowScriptedYmaps = ShowScriptedYmaps;
            LodManager.LODLightsEnabled = renderlodlights;
            LodManager.HDLightsEnabled = renderlights;
            BeginWorld();
            LodManager.UpdateHierarchy(renderworldVisibleYmapDict, camera);
            if (!TryPickOnGpu(spaceEnts))
            {
                PickWorld(spaceEnts);
            }
            EndWorld();

            RenderWorldYmapExtras();

            RenderWorldParticleFx();
        }

        private void InvalidateLodLights()
        {
            foreach (var updatelodlights in LodManager.UpdateLodLights)
            {
                renderableCache.UpdateEnabled(updatelodlights, context.Device);
            }
        }

        /// <summary>Picks what is drawn of the world, and hands it on. The GPU does the same in GpuWorldPickCS.</summary>
        /// <param name="again">The rest of the frame was done, and only the geometries are missing that the GPU was to draw.</param>
        private void PickWorld(IEnumerable<Entity>? spaceEnts, bool again = false)
        {
            LodManager.FindVisible();
            if (!again)
            {
                LodManager.UpdateLights();
                InvalidateLodLights();
            }
            FrameBenchmark.Lap(FramePhase.LodUpdate);


            var ents = LodManager.VisibleLeaves;

            for (int i = 0; i < ents.Count; i++)
            {
                var ent = ents[i];

                if (!RenderIsEntityFinalRender(ent))
                { continue; }

                if (ent.IsMlo)
                {
                    if (renderinteriors && (ent.MloInstance != null)) //render Mlo child entities...
                    {
                        VisibleMlos.Add(ent);
                        renderworldentities.Add(ent);//collisions rendering needs this
                        RenderWorldAddInteriorEntities(ent);
                    }
                }
                else
                {
                    var rndbl = GetArchetypeRenderable(ent.Archetype);
                    ent.LodManagerRenderable = rndbl;
                    if (rndbl != null)
                    {
                        RenderEntities.Add(ent);
                    }

                    var pent = ent.Parent;
                    if (waitforchildrentoload && (pent != null))
                    {
                        ref Renderable? parentRef = ref CollectionsMarshal.GetValueRefOrAddDefault(RequiredParents, pent, out bool alreadyExists);
                        if (!alreadyExists)
                        {
                            bool allok = true;
                            var pcnode = pent.LodManagerChildren?.First;
                            while (pcnode != null)
                            {
                                var pcent = pcnode.Value;
                                var pcrndbl = (pcent == ent) ? rndbl : GetArchetypeRenderable(pcent.Archetype);
                                pcent.LodManagerRenderable = pcrndbl;
                                pcnode = pcnode.Next;
                                //a child with no archetype draws nothing and never will - maps often null one out
                                //deliberately to drop an entity. Waiting on it pins the LOD over the HD forever.
                                allok = allok && ((pcrndbl != null) || (pcent.Archetype == null));
                            }
                            if (!allok)
                            {
                                rndbl = GetArchetypeRenderable(pent.Archetype);
                                pent.LodManagerRenderable = rndbl;
                                if (rndbl != null)
                                {
                                    RenderEntities.Add(pent);
                                    entitiesOutOfView.Add(pent);
                                    parentPlaces[pent] = ent;
                                }
                            }
                            parentRef = rndbl;
                        }
                    }


                }
            }





            if (spaceEnts != null)
            {
                foreach (var ae in spaceEnts) //used by active space entities (eg "bullets")
                {
                    if (ae.EntityDef == null) continue; //nothing to render...
                    ae.EntityDef.Distance = (ae.EntityDef.Position - camera.Position).Length();
                    renderworldentities.Add(ae.EntityDef);
                    entitiesOutOfView.Add(ae.EntityDef);
                }
            }



            if (renderentities)
            {
                for (int i = 0; i < renderworldentities.Count; i++)
                {
                    var ent = renderworldentities[i];
                    var rndbl = ent.LodManagerRenderable ?? GetArchetypeRenderable(ent.Archetype);
                    ent.LodManagerRenderable = rndbl;
                    if (rndbl != null)
                    {
                        RenderEntities.Add(ent);
                    }
                }

                if (!again)
                {
                    PrefetchVisible();
                }
                AddBatches();

                for (int i = 0; i < RenderEntities.Count; i++)
                {
                    var ent = RenderEntities[i];

                    var rndbl = ent.LodManagerRenderable as Renderable;

                    if (rndbl != null)
                    {
                        var rent = new RenderableEntity();
                        rent.Entity = ent;
                        rent.Renderable = rndbl;

                        if (HideEntities.ContainsKey(ent.EntityHash)) continue; //don't render hidden entities!

                        entityInView = !MapViewEnabled && !camera.IsMapView && !camera.IsOrthographic && !entitiesOutOfView.Contains(ent);
                        if (again)
                        {
                            shaders.WorldKey = GetWorldKey(ent);
                        }
                        RenderArchetype(ent.Archetype, ent, rent.Renderable, false);
                    }
                }
                entityInView = false;
            }
            else if (!again)
            {
                PrefetchVisible();
                AddBatches();
            }

            for (int i = 0; i < ents.Count; i++) //make sure to remove the renderable references to avoid hogging memory
            {
                var ent = ents[i];
                ent.LodManagerRenderable = null;
            }
            foreach (var ent in RequiredParents.Keys)
            {
                var pcnode = ent.LodManagerChildren?.First;
                while (pcnode != null)//maybe can improve performance of this
                {
                    var pcent = pcnode.Value;
                    pcent.LodManagerRenderable = null;
                    pcnode = pcnode.Next;
                }
            }


            for (int i = 0; i < renderworldentities.Count; i++)
            {
                renderworldentities[i].LodManagerRenderable = null;
            }
            FrameBenchmark.Entities = RenderEntities.Count;
            FrameBenchmark.Lap(FramePhase.EntitySubmit);
        }

        // Visible requests have priority. Rotate bounded speculative requests so a
        // large scene cannot submit its entire next LOD level in one frame.
        // It stays at 32 at high fps, and grows at low fps so nothing expires between turns.
        private void PrefetchVisible()
        {
            var prefetch = LodManager.PrefetchEntities;
            int requestCount = PrefetchRequestCount(prefetch.Count, frameSeconds, renderableCache.CacheTime);
            for (int i = 0; i < requestCount; i++)
            {
                streamingPrefetchCursor %= prefetch.Count;
                GetArchetypeRenderable(prefetch[streamingPrefetchCursor++].Archetype);
            }
        }

        private void ForgetPendingRenders()
        {
            // Do not retain archetypes after they leave the streaming area.
            expiredPendingRenders.Clear();
            foreach (var arch in pendingArchetypeRenders.Keys)
            {
                if (!ArchetypeRenderables.ContainsKey(arch))
                {
                    expiredPendingRenders.Add(arch);
                }
            }
            foreach (var arch in expiredPendingRenders)
            {
                pendingArchetypeRenders.Remove(arch);
            }
            expiredPendingRenders.Clear();
        }


        // Archetype/entity CExtensionDefParticleEffect previews: one sim per (entity, extension) within range.
        // Mirrors CVfxEntity::UpdatePtFxEntityAmbient: only ambient (fxType 0) extensions play continuously - the
        // other types fire on collision/shot/break/etc. The extension's fxName is an ENTITYFX_AMBIENT_PTFX tag
        // (e.g. AMB_BARREL_FIRE) naming the ptfx asset + effect. Names not in entityfx.dat are tried as raw effect
        // names in core/lc_core.
        public bool renderparticlefx = Settings.Default.RenderParticles;
        public float ParticleFxDistance = 150.0f;
        public int ParticleFxMaxPerEmitter = 250;
        private sealed class WorldParticleFx { public ParticleEffectInst? Inst; public bool IgnoreRotation; public int Frame; public bool Culled; }
        private sealed class WorldPtfxIndex
        {
            public Dictionary<string, RpfEntry> Ypts = new();                                            //asset name -> best .ypt entry
            public Dictionary<string, (string Asset, string Fx, bool IgnoreRotation)> EntityFx = new();  //ambient tag -> asset + effect
        }
        private readonly Dictionary<(YmapEntityDef, MetaWrapper), WorldParticleFx> worldParticleFx = new();
        private readonly List<(YmapEntityDef, MetaWrapper)> worldParticleFxExpired = new();
        private int worldParticleFxFrame;
        private Task<WorldPtfxIndex>? worldPtfxIndex;
        private readonly Dictionary<string, Task<YptFile?>> worldPtfxAssets = new();
        private static readonly string[] WorldPtfxFallbackAssets = ["core", "lc_core"];

        private void RenderWorldParticleFx()
        {
            worldParticleFxFrame++;
            var index = GetWorldPtfxIndex();
            if (renderparticlefx && renderentities && (index != null))
            {
                for (int i = 0; i < RenderEntities.Count; i++)
                {
                    var ent = RenderEntities[i];
                    if (HideEntities.ContainsKey(ent.EntityHash)) continue;
                    if ((ent.Position - camera.Position).Length() > ParticleFxDistance) continue;
                    AddWorldParticleFx(ent, ent.Archetype?.Extensions, index);
                    AddWorldParticleFx(ent, ent.Extensions, index);
                }
            }

            foreach (var kvp in worldParticleFx)
            {
                if (kvp.Value.Frame != worldParticleFxFrame) worldParticleFxExpired.Add(kvp.Key);
            }
            foreach (var key in worldParticleFxExpired) worldParticleFx.Remove(key);
            worldParticleFxExpired.Clear();

            foreach (var fx in worldParticleFx.Values)
            {
                fx.Culled = (fx.Inst == null) || IsWorldParticleFxCulled(fx.Inst);
                if (fx.Culled) continue; //culled effects pause (the game's default Update/RenderWhenCulled = off)
                fx.Inst!.Update(currentElapsedTime);
                RenderParticleModels(fx.Inst);
            }
        }

        // The effect rule's own distance + viewport culling (rmptfx ptxEffectInst culling), with fallbacks when unset.
        private bool IsWorldParticleFxCulled(ParticleEffectInst inst)
        {
            var rule = inst.Rule;
            float dist = (inst.Origin - camera.Position).Length();
            float culldist = ((rule.DistanceCullingMode != 0) && (rule.DistanceCullingCullDist > 0f)) ? rule.DistanceCullingCullDist : ParticleFxDistance;
            if (dist > culldist) return true;

            //sphere offset + radius scale by the final zoom, as ptxEffectInst's viewport culling does
            float zoom = Math.Max(1f, inst.CurrentZoom);
            float radius = ((rule.ViewportCullingMode != 0) && (rule.ViewportCullingSphereRadius > 0f)) ? rule.ViewportCullingSphereRadius : 10f;
            var centre = inst.Origin + inst.Orientation.Multiply(rule.ViewportCullingSphereOffset * zoom) - camera.Position; //frustum is camera-relative
            return !camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref centre, radius * zoom);
        }

        private void AddWorldParticleFx(YmapEntityDef ent, MetaWrapper[]? exts, WorldPtfxIndex index)
        {
            if (exts == null) return;
            foreach (var ext in exts)
            {
                if (ext is not MCExtensionDefParticleEffect pe) continue;
                if (pe.Data.fxType != 0) continue; //PT_AMBIENT_FX only; the rest are event-triggered
                var key = (ent, ext);
                if (!worldParticleFx.TryGetValue(key, out var fx))
                {
                    if (!TryCreateWorldParticleFx(pe, index, out var inst, out bool ignoreRot)) continue; //asset still loading, retry next frame
                    fx = new WorldParticleFx { Inst = inst, IgnoreRotation = ignoreRot };
                    worldParticleFx[key] = fx; //cache misses too, so unknown effects aren't looked up every frame
                }
                fx.Frame = worldParticleFxFrame;
                if (fx.Inst == null) continue;

                var d = pe.Data;
                var r = d.offsetRotation;
                fx.Inst.Origin = ent.Position + ent.Orientation.Multiply(d.offsetPosition * ent.Scale);
                //the entityfx.dat ROT column (ignoreRotation) skips SetOffsetRot; the entity's own rotation still applies
                fx.Inst.Orientation = fx.IgnoreRotation ? ent.Orientation : Quaternion.Multiply(ent.Orientation, new Quaternion(r.X, r.Y, r.Z, r.W));
            }
        }

        // False while a needed asset is still loading; true once resolved (inst is null if the effect wasn't found).
        private bool TryCreateWorldParticleFx(MCExtensionDefParticleEffect pe, WorldPtfxIndex index, out ParticleEffectInst? inst, out bool ignoreRotation)
        {
            inst = null;
            ignoreRotation = false;
            var name = pe.fxName?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(name)) return true;

            string[] assets = WorldPtfxFallbackAssets;
            string fxname = name;
            if (index.EntityFx.TryGetValue(name, out var efx))
            {
                assets = [efx.Asset];
                fxname = efx.Fx;
                ignoreRotation = efx.IgnoreRotation;
            }
            var hash = new MetaHash(JenkHash.GenHash(fxname));

            foreach (var asset in assets)
            {
                var task = GetWorldPtfxAsset(asset, index);
                if (!task.IsCompleted) return false;
                var ypt = task.IsCompletedSuccessfully ? task.Result : null;
                if ((ypt == null) || !ypt.EffectDict.TryGetValue(hash, out var rule)) continue;
                inst = new ParticleEffectInst(rule, ypt, gameFileCache);
                inst.spawnZoomScale = (pe.Data.scale > 0f) ? pe.Data.scale : 1f; //SetUserZoom(m_scale)
                inst.ParticleCap = ParticleFxMaxPerEmitter;
                if ((pe.Data.flags & 1) != 0) //m_hasTint: colour is a rage Color32 (ARGB)
                {
                    uint c = pe.Data.color;
                    inst.UserTint = new Vector4(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f, ((c >> 24) & 0xFF) / 255f);
                }
                return true;
            }
            return true;
        }

        private Task<YptFile?> GetWorldPtfxAsset(string asset, WorldPtfxIndex index)
        {
            if (!worldPtfxAssets.TryGetValue(asset, out var task))
            {
                var rpfman = gameFileCache.RpfMan;
                task = Task.Run(() => (index.Ypts.TryGetValue(asset, out var e) && (rpfman != null)) ? rpfman.GetFile<YptFile>(e) : null);
                worldPtfxAssets[asset] = task;
            }
            return task;
        }

        private WorldPtfxIndex? GetWorldPtfxIndex()
        {
            if ((worldPtfxIndex == null) || worldPtfxIndex.IsFaulted)
            {
                var gfc = gameFileCache;
                var rpfman = gfc.RpfMan;
                //RpfMan is assigned before its scan finishes - indexing then misses the late (update/mods/dlc) archives
                if (!gfc.IsInited || (rpfman == null)) return null;
                worldPtfxIndex = Task.Run(() =>
                {
                    var index = new WorldPtfxIndex();
                    //GameFileCache.AllRpfs honours the mods setting and is in load order, so the last copy wins
                    foreach (var rpf in gfc.AllRpfs)
                    {
                        if (rpf.AllEntries == null) continue;
                        foreach (var e in rpf.AllEntries)
                        {
                            if (!e.NameLower.EndsWith(".ypt")) continue;
                            if (e.Path.Contains("ptfx_lo.rpf") || e.Path.Contains("ptfx_hi.rpf")) continue; //quality variants of ptfx.rpf
                            index.Ypts[e.NameLower[..^4]] = e;
                        }
                    }

                    var text = rpfman.GetFileUTF8Text("update\\update.rpf\\common\\data\\effects\\entityfx.dat");
                    if (string.IsNullOrEmpty(text)) text = rpfman.GetFileUTF8Text("common:/data/effects/entityfx.dat");
                    ParseEntityFx(text, index.EntityFx);

                    ParticleClipRegions.EnsureLoaded(gfc);
                    return index;
                });
            }
            return worldPtfxIndex.IsCompletedSuccessfully ? worldPtfxIndex.Result : null;
        }

        // entityfx.dat ENTITYFX_AMBIENT_PTFX section: whitespace-separated rows "TAG PTFX_ASSET FX_NAME IGNORE_ROT ...",
        // '#' comments. Tags are looked up per fx type in the game, so only the ambient section is read.
        internal static void ParseEntityFx(string? text, Dictionary<string, (string Asset, string Fx, bool IgnoreRotation)> dict)
        {
            if (string.IsNullOrEmpty(text)) return;
            bool ambient = false;
            foreach (var rawline in text.Split('\n'))
            {
                var line = rawline;
                int c = line.IndexOf('#');
                if (c >= 0) line = line[..c];
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                if (parts[0] == "ENTITYFX_AMBIENT_PTFX_START") { ambient = true; continue; }
                if (parts[0] == "ENTITYFX_AMBIENT_PTFX_END") { ambient = false; continue; }
                if (!ambient || (parts.Length < 3)) continue;
                bool ignoreRot = (parts.Length > 3) && (parts[3] != "0");
                dict[parts[0].ToLowerInvariant()] = (parts[1].ToLowerInvariant(), parts[2].ToLowerInvariant(), ignoreRot);
            }
        }

        // Sprite pass for the world particle extensions. Call AFTER RenderQueued().
        public void RenderWorldParticleFxSprites()
        {
            foreach (var fx in worldParticleFx.Values)
            {
                if (!fx.Culled) RenderParticleEffect(fx.Inst);
            }
        }

        public void RenderWorld_Orig(Dictionary<MetaHash, YmapFile> renderworldVisibleYmapDict, IEnumerable<Entity>? spaceEnts)
        {
            renderworldentities.Clear();
            renderworldrenderables.Clear();
            VisibleYmaps.Clear();


            foreach (var ymap in renderworldVisibleYmapDict.Values)
            {
                if (!RenderWorldYmapIsVisible(ymap)) continue;
                VisibleYmaps.Add(ymap);
            }

            RenderWorldAdjustMapViewCamera();



            for (int y = 0; y < VisibleYmaps.Count; y++)
            {
                var ymap = VisibleYmaps[y];
                YmapFile? pymap = ymap.Parent;
                if ((pymap == null) && (ymap._CMapData.parent != 0))
                {
                    renderworldVisibleYmapDict.TryGetValue(ymap._CMapData.parent, out pymap);
                    ymap.Parent = pymap;
                }
                if (ymap.RootEntities != null)
                {
                    for (int i = 0; i < ymap.RootEntities.Length; i++)
                    {
                        var ent = ymap.RootEntities[i];
                        int pind = ent._CEntityDef.parentIndex;
                        if (pind >= 0) //connect root entities to parents if they have them..
                        {
                            YmapEntityDef? p = null;
                            if ((pymap != null) && (pymap.AllEntities != null))
                            {
                                if ((pind < pymap.AllEntities.Length))
                                {
                                    p = pymap.AllEntities[pind];
                                    ent.Parent = p;
                                    ent.ParentName = p._CEntityDef.archetypeName;
                                }
                            }
                            else
                            { }//should only happen if parent ymap not loaded yet...
                        }
                        RenderWorldRecurseCalcEntityVisibility(ent);
                    }
                }
            }

            for (int y = 0; y < VisibleYmaps.Count; y++)
            {
                var ymap = VisibleYmaps[y];
                if (ymap.RootEntities != null)
                {
                    for (int i = 0; i < ymap.RootEntities.Length; i++)
                    {
                        var ent = ymap.RootEntities[i];
                        RenderWorldRecurseAddEntities(ent);
                    }
                }
            }




            if (spaceEnts != null)
            {
                foreach (var ae in spaceEnts) //used by active space entities (eg "bullets")
                {
                    if (ae.EntityDef == null) continue; //nothing to render...
                    RenderWorldCalcEntityVisibility(ae.EntityDef);
                    renderworldentities.Add(ae.EntityDef);
                }
            }


            if (renderentities)
            {
                for (int i = 0; i < renderworldentities.Count; i++)
                {
                    var ent = renderworldentities[i];
                    var arch = ent.Archetype;
                    var pent = ent.Parent;
                    var drawable = gameFileCache.TryGetDrawable(arch);
                    var rndbl = TryGetRenderable(arch, drawable);
                    if ((rndbl != null) && rndbl.IsLoaded && (rndbl.AllTexturesLoaded || !waitforchildrentoload))
                    {
                        RenderableEntity rent = new RenderableEntity();
                        rent.Entity = ent;
                        rent.Renderable = rndbl;
                        renderworldrenderables.Add(rent);
                    }
                    else if (waitforchildrentoload)
                    {
                        //todo: render parent if children loading.......
                    }
                }
                for (int i = 0; i < renderworldrenderables.Count; i++)
                {
                    var rent = renderworldrenderables[i];
                    var ent = rent.Entity;
                    var arch = ent.Archetype;

                    if (HideEntities.ContainsKey(ent.EntityHash)) continue; //don't render hidden entities!

                    RenderArchetype(arch, ent, rent.Renderable, false);
                }
            }

            RenderWorldYmapExtras();
        }
        private void RenderWorldCalcEntityVisibility(YmapEntityDef ent)
        {
            float dist = (ent.Position - camera.Position).Length();

            if (MapViewEnabled)
            {
                dist = camera.OrthographicSize / MapViewDetail;
            }


            var loddist = ent._CEntityDef.lodDist;
            var cloddist = ent._CEntityDef.childLodDist;

            if (loddist <= 0.0f)//usually -1 or -2
            {
                if (ent.Archetype != null)
                {
                    loddist = ent.Archetype.LodDist * renderworldLodDistMult;
                }
            }
            else if (ent._CEntityDef.lodLevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD)
            {
                loddist *= renderworldDetailDistMult * 1.5f; //orphan view dist adjustment...
            }
            else
            {
                loddist *= renderworldLodDistMult;
            }


            if (cloddist <= 0)
            {
                if (ent.Archetype != null)
                {
                    cloddist = ent.Archetype.LodDist * renderworldLodDistMult;
                }
            }
            else
            {
                cloddist *= renderworldLodDistMult;
            }


            ent.Distance = dist;
            ent.IsVisible = (dist <= loddist);
            ent.ChildrenVisible = (dist <= cloddist) && (ent._CEntityDef.numChildren > 0);



            if (renderworldMaxLOD != rage__eLodType.LODTYPES_DEPTH_ORPHANHD)
            {
                if ((ent._CEntityDef.lodLevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD) ||
                    (ent._CEntityDef.lodLevel < renderworldMaxLOD))
                {
                    ent.IsVisible = false;
                    ent.ChildrenVisible = false;
                }
                if (ent._CEntityDef.lodLevel == renderworldMaxLOD)
                {
                    ent.ChildrenVisible = false;
                }
            }
        }
        private void RenderWorldRecurseCalcEntityVisibility(YmapEntityDef ent)
        {
            RenderWorldCalcEntityVisibility(ent);
            if (ent.ChildrenVisible)
            {
                if (ent.Children != null)
                {
                    for (int i = 0; i < ent.Children.Length; i++)
                    {
                        var child = ent.Children[i];
                        if (child.Ymap == ent.Ymap)
                        {
                            RenderWorldRecurseCalcEntityVisibility(child);
                        }
                    }
                }
            }
        }
        private void RenderWorldRecurseAddEntities(YmapEntityDef ent)
        {
            bool hide = ent.ChildrenVisible;
            bool force = (ent.Parent != null) && ent.Parent.ChildrenVisible && !hide;
            if (force || (ent.IsVisible && !hide))
            {
                if (ent.Archetype != null)
                {
                    if (!RenderIsEntityFinalRender(ent)) return;


                    if (!RenderLodManager.EntityInFrustum(camera,ent))
                    {
                        return;
                    }


                    renderworldentities.Add(ent);


                    if (renderinteriors && ent.IsMlo && (ent.MloInstance != null)) //render Mlo child entities...
                    {
                        RenderWorldAddInteriorEntities(ent);
                    }

                }
            }
            if (ent.IsVisible && ent.ChildrenVisible && (ent.Children != null))
            {
                for (int i = 0; i < ent.Children.Length; i++)
                {
                    var child = ent.Children[i];
                    if (child.Ymap == ent.Ymap)
                    {
                        RenderWorldRecurseAddEntities(ent.Children[i]);
                    }
                }
            }
        }

        private bool RenderWorldYmapIsVisible(YmapFile ymap)
        {
            if (!ShowScriptedYmaps)
            {
                if ((ymap._CMapData.flags & 1) > 0)
                    return false;
            }

            if (!ymap.HasChanged)//don't cull edited project ymaps, because extents may not have been updated!
            {
                var eemin = ymap._CMapData.entitiesExtentsMin;
                var eemax = ymap._CMapData.entitiesExtentsMax;
                bool visible = false;
                if (MapViewEnabled)//don't do front clipping in 2D mode
                {
                    visible = camera.ViewFrustum.ContainsAABBNoFrontClipNoOpt(ref eemin, ref eemax);
                }
                else
                {
                    visible = camera.ViewFrustum.ContainsAABBNoClipNoOpt(ref eemin, ref eemax);
                }
                if (!visible)
                {
                    return false;
                }
            }

            return true;
        }
        private void RenderWorldAddInteriorEntities(YmapEntityDef ent)
        {
            interiorLighting.Consider(ent, camera.Position);
            var cancull = !camera.IsMapView && !camera.IsOrthographic;//only frustum cull interior entities in perspective view
            if (ent?.MloInstance?.Entities != null)
            {
                for (int j = 0; j < ent.MloInstance.Entities.Length; j++)
                {
                    var intent = ent.MloInstance.Entities[j];
                    if (intent?.Archetype == null) continue; //missing archetype...
                    if (!RenderIsEntityFinalRender(intent)) continue; //proxy or something..

                    intent.IsVisible = true;

                    if (cancull && !RenderLodManager.EntityInFrustum(camera,intent))
                    {
                        continue; //frustum cull interior ents
                    }

                    renderworldentities.Add(intent);
                }
            }
            if (ent?.MloInstance?.EntitySets != null)
            {
                for (int e = 0; e < ent.MloInstance.EntitySets.Length; e++)
                {
                    var entityset = ent.MloInstance.EntitySets[e];
                    if ((entityset == null) || (!entityset.VisibleOrForced)) continue;

                    var entities = entityset.Entities;
                    if (entities == null) continue;
                    for (int i = 0; i < entities.Count; i++)
                    {
                        var intent = entities[i];
                        if (intent?.Archetype == null) continue; //missing archetype...
                        if (!RenderIsEntityFinalRender(intent)) continue; //proxy or something..

                        intent.IsVisible = true;

                        if (cancull && !RenderLodManager.EntityInFrustum(camera,intent))
                        {
                            continue; //frustum cull interior ents
                        }

                        renderworldentities.Add(intent);

                    }
                }
            }
        }

        private void RenderWorldAdjustMapViewCamera()
        {
            if (MapViewEnabled)
            {
                //find the max Z value for positioning camera in map view, to help shadows
                //float minZ = float.MaxValue;
                float maxZ = float.MinValue;
                float cvwidth = camera.OrthographicSize * camera.AspectRatio * 0.5f;
                float cvheight = camera.OrthographicSize * 0.5f;
                float cvwmin = camera.Position.X - cvwidth; //TODO:make all these vars global...
                float cvwmax = camera.Position.X + cvwidth;
                float cvhmin = camera.Position.Y - cvheight;
                float cvhmax = camera.Position.Y + cvheight;

                for (int y = 0; y < VisibleYmaps.Count; y++)
                {
                    var ymap = VisibleYmaps[y];
                    if (ymap.AllEntities != null)
                    {
                        for (int i = 0; i < ymap.AllEntities.Length; i++)//this is bad
                        {
                            var ent = ymap.AllEntities[i];
                            if ((ent.Position.Z < 1000.0f) && (ent.BSRadius < 500.0f))
                            {
                                if ((ent.BBMax.X > cvwmin) && (ent.BBMin.X < cvwmax) && (ent.BBMax.Y > cvhmin) && (ent.BBMin.Y < cvhmax))
                                {
                                    //minZ = Math.Min(minZ, ent.BBMin.Z);
                                    maxZ = Math.Max(maxZ, ent.BBMax.Z + 50.0f);//add some bias to avoid clipping things...
                                }
                            }
                        }
                    }
                }

                //move the camera closer to the geometry, to help shadows in map view.
                if (maxZ == float.MinValue) maxZ = 1000.0f;
                camera.Position.Z = Math.Min(maxZ, 1000.0f);
                camera.ViewFrustum.Position = camera.Position;
            }
        }
        private void RenderWorldYmapExtras()
        {
            if (rendercars)
            {
                for (int y = 0; y < VisibleYmaps.Count; y++)
                {
                    var ymap = VisibleYmaps[y];
                    if (ymap.CarGenerators != null)
                    {
                        RenderYmapCarGenerators(ymap);
                    }
                }
            }
            if (rendergrass && (renderworldMaxLOD == rage__eLodType.LODTYPES_DEPTH_ORPHANHD)) //hide grass with orphans
            {
                for (int y = 0; y < VisibleYmaps.Count; y++)
                {
                    var ymap = VisibleYmaps[y];
                    if (ymap.GrassInstanceBatches != null)
                    {
                        RenderYmapGrass(ymap);
                    }
                }
            }
            if (renderdistlodlights && timecycle.IsNightTime)
            {
                for (int y = 0; y < VisibleYmaps.Count; y++)
                {
                    var ymap = VisibleYmaps[y];
                    if (ymap.DistantLODLights != null)
                    {
                        RenderYmapDistantLODLights(ymap);
                    }
                }
            }
            if (renderlodlights && shaders.deferred)
            {
                for (int y = 0; y < VisibleYmaps.Count; y++)
                {
                    var ymap = VisibleYmaps[y];
                    if (ymap.LODLights != null)
                    {
                        RenderYmapLODLights(ymap);
                    }
                }
            }
        }




        private bool RenderIsEntityFinalRender(YmapEntityDef ent)
        {
            var arch = ent.Archetype;
            if (arch == null) return false;

            if (arch.Type == MetaName.CTimeArchetypeDef)
            {
                if (!(rendertimedents && (rendertimedentsalways || arch.IsActive(timeofday)))) return false;
                //archflags = arch._BaseArchetypeDef.flags;
            }
            //else if (arch.Type == MetaName.CMloArchetypeDef)
            //{
            //    archflags = arch._BaseArchetypeDef.flags;
            //}
            return renderproxies || !IsProxy(ent, arch); //filter out proxy entities...
        }

        /// <summary>Whether an entity is only there for shadows or reflections.</summary>
        internal static bool IsProxy(YmapEntityDef ent, Archetype arch)
        {
            bool isshadowproxy = false;
            bool isreflproxy = false;
            uint archflags = arch._BaseArchetypeDef.flags;
            ////switch (archflags)
            ////{
            ////    //case 8192:  //8192: is YTYP no shadow rendering  - CP
            ////    case 2048:      //000000000000000000100000000000  shadow proxies...
            ////    case 536872960: //100000000000000000100000000000    tunnel refl/shadow prox?
            ////        isshadowproxy = true; break;
            ////}
            if ((archflags & 2048) > 0)
            {
                isshadowproxy = true;
            }

            //if ((ent.CEntityDef.flags & 1572864) == 1572864)
            //{
            //    isreflproxy = true;
            //}

            switch (ent._CEntityDef.flags)
            {
                case 135790592: //001000000110000000000000000000    prewater proxy (golf course)
                case 135790593: //001000000110000000000000000001    water refl proxy? (mike house)
                case 672661504: //101000000110000000000000000000    vb_ca_prop_tree_reflprox_2
                case 536870912: //100000000000000000000000000000    vb_05_emissive_mirroronly
                case 35127296:  //000010000110000000000000000000    tunnel refl proxy?
                case 39321602:  //000010010110000000000000000010    mlo reflection?
                    isreflproxy = true; break;
                    //nonproxy is:  //000000000110000000000000001000   (1572872)
                    //              //000000000110000000000000000000
            }
            return isshadowproxy || isreflproxy;
        }
        private bool RenderIsModelFinalRender(RenderableModel model)
        {

            if ((model.Mask & 1) == 0) //smallest bit is proxy/"final render" bit? seems to work...
            {
                return renderproxies;
            }
            return true;

            //switch (model.Unk2Ch)
            //{
            //    case 65784:  //0000010000000011111000  //reflection proxy?
            //    case 65788:  //0000010000000011111100
            //    case 131312: //0000100000000011110000  //reflection proxy?
            //    case 131320: //0000100000000011111000  //reflection proxy?
            //    case 131324: //0000100000000011111100  //shadow/reflection proxy?
            //    case 196834: //0000110000000011100010 //shadow proxy? (tree branches)
            //    case 196848: //0000110000000011110000  //reflection proxy?
            //    case 196856: //0000110000000011111000 //reflection proxy? hotel nr golf course
            //    case 262392: //0001000000000011111000  //reflection proxy?
            //    case 327932: //0001010000000011111100  //reflection proxy? (alamo/sandy shores)
            //    case 983268: //0011110000000011100100  //big reflection proxy?
            //    case 2293988://1000110000000011100100  //big reflection proxy?
            //                 //case 1442047://golf course water proxy, but other things also
            //                 //case 1114367://mike house water proxy, but other things also
            //        return renderproxies;
            //}
            //return true;
        }




        private readonly Dictionary<Archetype, long> pendingArchetypeRenders = new();
        private readonly List<Archetype> expiredPendingRenders = new();

        private Renderable? GetArchetypeRenderable(Archetype? arch)
        {
            if (arch == null) return null;

            Renderable? rndbl = null;
            if (!ArchetypeRenderables.TryGetValue(arch, out rndbl))
            {
                var drawable = gameFileCache.TryGetDrawable(arch);
                rndbl = TryGetRenderable(arch, drawable);
                ArchetypeRenderables[arch] = rndbl;
                AddFound(arch, IsReady(rndbl) ? rndbl : null);
            }
            if (IsReady(rndbl))
            {
                pendingArchetypeRenders.Remove(arch);
                return rndbl;
            }
            var now = Environment.TickCount64;
            if (!pendingArchetypeRenders.TryGetValue(arch, out var since))
            {
                pendingArchetypeRenders[arch] = now;
            }
            else if (since != long.MinValue && now - since >= 10000)
            {
                pendingArchetypeRenders[arch] = long.MinValue;
                var reason = rndbl == null
                    ? "drawable unavailable (drawable dictionary " + arch.DrawableDict + ")"
                    : !rndbl.IsLoaded
                        ? "GPU geometry unavailable (queued=" + rndbl.LoadQueued + ", bytes=" + rndbl.DataSize + ")"
                        : "texture dictionaries still loading: " + string.Join(", ",
                            (rndbl.SDtxds ?? []).Where(t => !t.Loaded).Select(t => t.Name));
                LodDiag.Report("Render asset '" + arch.Hash + "' unavailable for 10 seconds: " + reason);
            }
            return null;
        }




        public void RenderYmap(YmapFile? ymap)
        {
            if (ymap == null) return;
            if (!ymap.Loaded) return;

            if ((ymap.AllEntities != null) && (ymap.RootEntities != null))
            {
                if (usedynamiclod)
                {
                    for (int i = 0; i < ymap.RootEntities.Length; i++)
                    {
                        RenderYmapLOD(ymap.RootEntities[i].Ymap, ymap.RootEntities[i]);
                    }
                }
                else
                {
                    var ents = renderchildents ? ymap.AllEntities : ymap.RootEntities;
                    for (int i = 0; i < ents.Length; i++)
                    {
                        var ent = ents[i];
                        if (renderchildents && ent.Children != null) continue;
                        //if (rootent.CEntityDef.parentIndex == -1) continue;
                        var arch = ent.Archetype;
                        if (arch != null)
                        {
                            bool timed = (arch.Type == MetaName.CTimeArchetypeDef);
                            if (!timed || (rendertimedents && (rendertimedentsalways || arch.IsActive(timeofday))))
                            {
                                RenderArchetype(arch, ent);
                            }
                        }
                        else
                        {
                            //couldn't find archetype...
                        }
                    }
                }
            }

            if (rendercars && ymap.CarGenerators != null)
            {
                RenderYmapCarGenerators(ymap);
            }
            if (rendergrass && (ymap.GrassInstanceBatches != null))
            {
                RenderYmapGrass(ymap);
            }
            if (renderdistlodlights && timecycle.IsNightTime && (ymap.DistantLODLights != null))
            {
                RenderYmapDistantLODLights(ymap);
            }

        }
        private bool RenderYmapLOD(YmapFile? ymap, YmapEntityDef entity)
        {
            if (ymap == null || !ymap.Loaded) return false;

            ymap.EnsureChildYmaps(gameFileCache);

            var arch = entity.Archetype;
            if (arch != null)
            {
                bool timed = (arch.Type == MetaName.CTimeArchetypeDef);
                if (!timed || (rendertimedents && (rendertimedentsalways || arch.IsActive(timeofday))))
                {
                    bool usechild = false;
                    Vector3 camrel = entity.Position - camera.Position;
                    float dist = (camrel + entity.BSCenter).Length();
                    entity.Distance = dist;
                    float rad = arch.BSRadius;
                    float loddist = entity._CEntityDef.lodDist;
                    if (loddist < 1.0f)
                    {
                        loddist = 200.0f;
                    }
                    float mindist = Math.Max(dist - rad, 1.0f) * lodthreshold;
                    if (mindist < loddist)
                    {
                        //recurse...
                        var children = entity.ChildrenMerged;
                        if ((children != null))
                        {
                            usechild = true;
                            for (int i = 0; i < children.Length; i++)
                            {
                                var childe = children[i];
                                if (!RenderYmapLOD(childe.Ymap, childe))
                                {
                                    if (waitforchildrentoload)
                                    {
                                        usechild = false; //might cause some overlapping, but should reduce things disappearing
                                    }
                                }
                            }
                        }
                        if (!entity.ChildrenRendered)
                        {
                            entity.ChildrenRendered = usechild;
                        }
                    }
                    else
                    {
                        entity.ChildrenRendered = false;
                    }
                    if (!usechild && !entity.ChildrenRendered)
                    {

                        if (renderinteriors && entity.IsMlo) //render Mlo child entities...
                        {
                            if ((entity.MloInstance != null) && (entity.MloInstance.Entities != null))
                            {
                                for (int j = 0; j < entity.MloInstance.Entities.Length; j++)
                                {
                                    var intent = entity.MloInstance.Entities[j];
                                    var intarch = intent.Archetype;
                                    if (intarch == null) continue; //missing archetype...
                                    if (!RenderIsEntityFinalRender(intent)) continue; //proxy or something..
                                    RenderArchetype(intarch, intent);
                                }
                            }
                        }


                        return RenderArchetype(arch, entity);
                    }
                    return true;
                }

            }
            return false;
        }



        private void RenderYmapGrass(YmapFile ymap)
        {
            //enqueue ymap grass instance batches for rendering

            if (ymap.GrassInstanceBatches == null) return;

            foreach (var batch in ymap.GrassInstanceBatches)
            {
                batch.CamRel = batch.Position - camera.Position;
                //batch.Distance = batch.CamRel.Length();

                float lodDist = batch.Batch.lodDist * renderworldDetailDistMult;//maybe add grass dist mult
                //if (batch.Distance > lodDist) continue; //too far away..

                lodDist *= 0.75f; //reduce it just a bit to improve performance... remove this later

                float cx = camera.Position.X;
                float cy = camera.Position.Y;
                float cz = camera.Position.Z;
                if (cx < (batch.AABBMin.X - lodDist)) continue;
                if (cx > (batch.AABBMax.X + lodDist)) continue;
                if (cy < (batch.AABBMin.Y - lodDist)) continue;
                if (cy > (batch.AABBMax.Y + lodDist)) continue;
                if (cz < (batch.AABBMin.Z - lodDist)) continue;
                if (cz > (batch.AABBMax.Z + lodDist)) continue;


                var bscent = batch.CamRel;
                float bsrad = batch.Radius;
                if (!camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref bscent, bsrad))
                {
                    continue; //frustum cull grass batches...
                }

                var arch = batch.Archetype;
                var drbl = gameFileCache.TryGetDrawable(arch);
                var rndbl = TryGetRenderable(arch, drbl);
                var instb = renderableCache.GetRenderableInstanceBatch(batch);
                if (rndbl == null) continue; //no renderable
                if (!(rndbl.IsLoaded && (rndbl.AllTexturesLoaded || !waitforchildrentoload))) continue; //not loaded yet
                if ((instb == null) || !instb.IsLoaded) continue;

                instb.CamRel = instb.Position - camera.Position;//to gracefully handle batch size changes

                RenderableInstanceBatchInst binst = new RenderableInstanceBatchInst();
                binst.Batch = instb;
                binst.Renderable = rndbl;

                shaders.Enqueue(ref binst);

            }

        }



        private void RenderYmapLODLights(YmapFile ymap)
        {
            if (ymap.LODLights == null) return;
            if (ymap.Parent?.DistantLODLights == null) return; //need to get lodlights positions from parent (distlodlights)

            RenderableLODLights lights = renderableCache.GetRenderableLODLights(ymap);
            if (!lights.IsLoaded) return;

            shaders.Enqueue(lights);

        }

        private void RenderYmapDistantLODLights(YmapFile ymap)
        {
            //enqueue ymap DistantLODLights instance batch for rendering

            if (ymap.DistantLODLights == null) return;

            switch (ymap.DistantLODLights.CDistantLODLight.category)
            {
                case 0: //distlodlights_small009.ymap
                case 1: //distlodlights_medium000.ymap
                case 2: //distlodlights_large000.ymap
                    break;
                default:
                    break;
            }

            RenderableDistantLODLights lights = renderableCache.GetRenderableDistantLODLights(ymap.DistantLODLights);
            if (!lights.IsLoaded) return;


            uint ytdhash = 3154743001; //"graphics"
            uint texhash = 2236244673; //"distant_light"
            var graphicsytd = gameFileCache.GetYtd(ytdhash);
            Texture? lighttex = null;
            if ((graphicsytd != null) && (graphicsytd.Loaded) && (graphicsytd.TextureDict != null) && (graphicsytd.TextureDict.Dict != null))
            {
                graphicsytd.TextureDict.Dict.TryGetValue(texhash, out lighttex);
            }

            if (lighttex == null) return;
            RenderableTexture? lightrtex = null;
            if (lighttex != null)
            {
                lightrtex = renderableCache.GetRenderableTexture(lighttex);
            }
            if (lightrtex == null) return;
            if (!lightrtex.IsLoaded) return;

            lights.Texture = lightrtex;

            shaders.Enqueue(lights);
        }

        private void RenderYmapCarGenerators(YmapFile ymap)
        {

            if (ymap.CarGenerators == null) return;

            var maxdist = 200 * renderworldDetailDistMult;
            var maxdist2 = maxdist * maxdist;

            for (int i = 0; i < ymap.CarGenerators.Length; i++)
            {
                var cg = ymap.CarGenerators[i];

                var bscent = cg.Position - camera.Position;
                float bsrad = cg._CCarGen.perpendicularLength;
                if (bscent.LengthSquared() > maxdist2) continue; //don't render distant cars..
                if (!camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref bscent, bsrad))
                {
                    continue; //frustum cull cars...
                }


                Quaternion cgtrn = Quaternion.RotationAxis(Vector3.UnitZ, (float)Math.PI * -0.5f); //car fragments currently need to be rotated 90 deg right...
                Quaternion cgori = Quaternion.Multiply(cg.Orientation, cgtrn);

                RenderCar(cg.Position, cgori, cg._CCarGen.carModel, cg._CCarGen.popGroup);
            }

        }





        public bool RenderFragment(Archetype? arch, YmapEntityDef? ent, FragType f, uint txdhash = 0, ClipMapEntry? animClip = null)
        {

            RenderDrawable(f.Drawable, arch, ent, txdhash, null, null, animClip);

            if (f.DrawableCloth != null) //cloth
            {
                RenderDrawable(f.DrawableCloth, arch, ent, txdhash, null, null, animClip);
            }

            //vehicle wheels...
            if ((f.PhysicsLODGroup != null) && (f.PhysicsLODGroup.PhysicsLOD1 != null))
            {
                var pl1 = f.PhysicsLODGroup.PhysicsLOD1;
                //var groupnames = pl1?.GroupNames?.data_items;
                var groups = pl1.Groups?.data_items;

                FragDrawable? wheel_f = null;
                FragDrawable? wheel_r = null;

                if (pl1.Children?.data_items != null)
                {
                    for (int i = 0; i < pl1.Children.data_items.Length; i++)
                    {
                        var pch = pl1.Children.data_items[i];

                        //var groupname = pch.GroupNameHash;
                        //if ((pl1.Groups?.data_items != null) && (i < pl1.Groups.data_items.Length))
                        //{
                        //    //var group = pl1.Groups.data_items[i];
                        //}

                        if ((pch.Drawable1 != null) && (pch.Drawable1.AllModels.Length != 0))
                        {

                            switch (pch.BoneTag)
                            {
                                case 27922: //wheel_lf
                                case 26418: //wheel_rf
                                    wheel_f = pch.Drawable1;
                                    break;
                                case 29921: //wheel_lm1
                                case 29922: //wheel_lm2
                                case 29923: //wheel_lm3
                                case 27902: //wheel_lr
                                case 5857:  //wheel_rm1
                                case 5858:  //wheel_rm2
                                case 5859:  //wheel_rm3
                                case 26398: //wheel_rr
                                    wheel_r = pch.Drawable1;
                                    break;
                                default:

                                    RenderDrawable(pch.Drawable1, arch, ent, txdhash, null, null, animClip);

                                    break;
                            }

                        }
                        else
                        { }
                        if ((pch.Drawable2 != null) && (pch.Drawable2.AllModels.Length != 0))
                        {
                            RenderDrawable(pch.Drawable2, arch, ent, txdhash, null, null, animClip);
                        }
                        else
                        { }
                    }

                    if ((wheel_f != null) || (wheel_r != null))
                    {
                        for (int i = 0; i < pl1.Children.data_items.Length; i++)
                        {
                            var pch = pl1.Children.data_items[i];
                            var dwbl = pch.Drawable1;
                            FragDrawable? dwblcopy = null;
                            switch (pch.BoneTag)
                            {
                                case 27922: //wheel_lf
                                case 26418: //wheel_rf
                                    dwblcopy = wheel_f != null ? wheel_f : wheel_r;
                                    break;
                                case 29921: //wheel_lm1
                                case 29922: //wheel_lm2
                                case 29923: //wheel_lm3
                                case 27902: //wheel_lr
                                case 5857:  //wheel_rm1
                                case 5858:  //wheel_rm2
                                case 5859:  //wheel_rm3
                                case 26398: //wheel_rr
                                    dwblcopy = wheel_r != null ? wheel_r : wheel_f;
                                    break;
                                default:
                                    break;
                            }
                            //switch (pch.GroupNameHash)
                            //{
                            //    case 3311608449: //wheel_lf
                            //    case 1705452237: //wheel_lm1
                            //    case 1415282742: //wheel_lm2
                            //    case 3392433122: //wheel_lm3
                            //    case 133671269:  //wheel_rf
                            //    case 2908525601: //wheel_rm1
                            //    case 2835549038: //wheel_rm2
                            //    case 4148013026: //wheel_rm3
                            //        dwblcopy = wheel_f != null ? wheel_f : wheel_r;
                            //        break;
                            //    case 1695736278: //wheel_lr
                            //    case 1670111368: //wheel_rr
                            //        dwblcopy = wheel_r != null ? wheel_r : wheel_f;
                            //        break;
                            //    default:
                            //        break;
                            //}

                            if (dwblcopy != null)
                            {
                                if (dwbl != null)
                                {
                                    if ((dwbl != dwblcopy) && (dwbl.AllModels.Length == 0))
                                    {
                                        dwbl.Owner = dwblcopy;
                                        dwbl.AllModels = dwblcopy.AllModels; //hopefully this is all that's need to render, otherwise drawable is actually getting edited!
                                        //dwbl.DrawableModelsHigh = dwblcopy.DrawableModelsHigh;
                                        //dwbl.DrawableModelsMedium = dwblcopy.DrawableModelsMedium;
                                        //dwbl.DrawableModelsLow = dwblcopy.DrawableModelsLow;
                                        //dwbl.DrawableModelsVeryLow = dwblcopy.DrawableModelsVeryLow;
                                        //dwbl.VertexDecls = dwblcopy.VertexDecls;
                                    }

                                    RenderDrawable(dwbl, arch, ent, txdhash /*, null, null, animClip*/);

                                }
                                else
                                { }
                            }
                            else
                            { }
                        }
                    }

                }
            }


            bool isselected = SelectionFlagsTestAll || (f.Drawable == SelectedDrawable);
            if (isselected)
            {
                var darr = f.DrawableArray?.data_items;
                if (darr != null)
                {
                    for (int i = 0; i < darr.Length; i++)
                    {
                        RenderDrawable(darr[i], arch, ent, txdhash, null, null, animClip);
                    }
                }
            }



            if (renderfragwindows)
            {
                var colblu = (uint)(new Color(0, 0, 255, 255).ToRgba());
                var colred = (uint)(new Color(255, 0, 0, 255).ToRgba());
                var eori = Quaternion.Identity;
                var epos = Vector3.Zero;
                if (ent != null)
                {
                    eori = ent.Orientation;
                    epos = ent.Position;
                }

                if (f.GlassWindows?.data_items != null)
                {
                    for (int i = 0; i < f.GlassWindows.data_items.Length; i++)
                    {
                        var gw = f.GlassWindows.data_items[i];
                        var projt = gw.ProjectionRow1;//row0? or row3? maybe investigate more
                        var proju = gw.ProjectionRow2;//row1 of XYZ>UV projection
                        var projv = gw.ProjectionRow3;//row2 of XYZ>UV projection
                        //var unk01 = new Vector2(gw.UnkFloat13, gw.UnkFloat14);//offset?
                        //var unk02 = new Vector2(gw.UnkFloat15, gw.UnkFloat16);//scale? sum of this and above often gives integers eg 1, 6
                        //var thick = gw.Thickness; //thickness of the glass
                        //var unkuv = new Vector2(gw.UnkFloat18, gw.UnkFloat19); //another scale in UV space..?
                        //var tangt = gw.Tangent;//direction of surface tangent
                        //var bones = f.Drawable?.SkeletonData?.Bones?.Items; //todo: use bones instead?
                        var grp = gw.Group;
                        var grplod = gw.GroupLOD;
                        var xforms = grplod?.FragTransforms?.Matrices;
                        var xoffs = Vector3.Zero;
                        if ((grp != null) && (xforms != null) && (grp.ChildIndex < xforms.Length) && (grplod != null))
                        {
                            var xform = xforms[grp.ChildIndex];
                            xoffs = xform.TranslationVector + grplod.PositionOffset;
                        }
                        var m = new Matrix();
                        m.Row1 = new Vector4(projt, 0);
                        m.Row2 = new Vector4(proju, 0);
                        m.Row3 = new Vector4(projv, 0);
                        m.Row4 = new Vector4(xoffs, 1);
                        var v0 = m.Multiply(new Vector3(1, 0, 0));
                        var v1 = m.Multiply(new Vector3(1, 0, 1));
                        var v2 = m.Multiply(new Vector3(1, 1, 1));
                        var v3 = m.Multiply(new Vector3(1, 1, 0));
                        var c0 = eori.Multiply(v0) + epos;
                        var c1 = eori.Multiply(v1) + epos;
                        var c2 = eori.Multiply(v2) + epos;
                        var c3 = eori.Multiply(v3) + epos;
                        RenderSelectionLine(c0, c1, colblu);
                        RenderSelectionLine(c1, c2, colblu);
                        RenderSelectionLine(c2, c3, colblu);
                        RenderSelectionLine(c3, c0, colblu);
                        //RenderSelectionLine(c0, c0 + tangt, colred);
                    }
                }
                if (f.VehicleGlassWindows?.Windows != null)
                {
                    for (int i = 0; i < f.VehicleGlassWindows.Windows.Length; i++)
                    {
                        var vgw = f.VehicleGlassWindows.Windows[i];
                        //var grp = vgw.Group;
                        //var grplod = vgw.GroupLOD;
                        var m = vgw.Projection;
                        m.M44 = 1.0f;
                        m.Transpose();
                        m.Invert();//ouch
                        var min = (new Vector3(0, 0, 0));
                        var max = (new Vector3(vgw.ShatterMapWidth, vgw.ItemDataCount, 1));
                        var v0 = m.MultiplyW(new Vector3(min.X, min.Y, 0));
                        var v1 = m.MultiplyW(new Vector3(min.X, max.Y, 0));
                        var v2 = m.MultiplyW(new Vector3(max.X, max.Y, 0));
                        var v3 = m.MultiplyW(new Vector3(max.X, min.Y, 0));
                        var c0 = eori.Multiply(v0) + epos;
                        var c1 = eori.Multiply(v1) + epos;
                        var c2 = eori.Multiply(v2) + epos;
                        var c3 = eori.Multiply(v3) + epos;
                        RenderSelectionLine(c0, c1, colblu);
                        RenderSelectionLine(c1, c2, colblu);
                        RenderSelectionLine(c2, c3, colblu);
                        RenderSelectionLine(c3, c0, colblu);
                        if (vgw.ShatterMap != null)
                        {
                            var width = vgw.ShatterMapWidth;
                            var height = vgw.ShatterMap.Length;
                            for (int y = 0; y < height; y++)
                            {
                                var smr = vgw.ShatterMap[y];
                                for (int x = 0; x < width; x++)
                                {
                                    var v = smr.GetValue(x);
                                    if ((v < 0) || (v > 255)) continue;
                                    var col = (uint)(new Color(v, v, v, 127).ToRgba());
                                    v0 = m.MultiplyW(new Vector3(x, y, 0));
                                    v1 = m.MultiplyW(new Vector3(x, y+1, 0));
                                    v2 = m.MultiplyW(new Vector3(x+1, y+1, 0));
                                    v3 = m.MultiplyW(new Vector3(x+1, y, 0));
                                    c0 = eori.Multiply(v0) + epos;
                                    c1 = eori.Multiply(v1) + epos;
                                    c2 = eori.Multiply(v2) + epos;
                                    c3 = eori.Multiply(v3) + epos;
                                    RenderSelectionQuad(c0, c1, c2, c3, col);//extra ouch
                                }
                            }
                        }

                    }
                }
            }


            return true;
        }

        public bool RenderArchetype(Archetype? arche, YmapEntityDef? entity, Renderable? rndbl = null, bool cull = true, ClipMapEntry? animClip = null)
        {
            //enqueue a single archetype for rendering.
            interiorLighting.Consider(entity?.MloParent ?? entity, camera.Position);

            if (arche == null) return false;

            Vector3 entpos = (entity != null) ? entity.Position : Vector3.Zero;
            Vector3 camrel = entpos - camera.Position;

            Quaternion orientation = Quaternion.Identity;
            Vector3 scale = Vector3.One;
            Vector3 bscent = camrel;
            if (entity != null)
            {
                orientation = entity.Orientation;
                scale = entity.Scale;
                bscent += entity.BSCenter;
            }
            else
            {
                bscent += arche.BSCenter;
            }

            float bsrad = arche.BSRadius;// * scale;
            if (cull)
            {
                if (!camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref bscent, bsrad))
                {
                    return true; //culled - not visible; don't render, but pretend we did for LOD purposes..
                }
            }

            float dist = bscent.Length();

            if (boundsmode == BoundsShaderMode.Sphere && !geometryOnly)
            {
                if ((bsrad < renderboundsmaxrad) && (dist < renderboundsmaxdist))
                {
                    MapSphere ms = new MapSphere();
                    ms.CamRelPos = bscent;
                    ms.Radius = bsrad;
                    BoundingSpheres.Add(ms);
                }
            }
            if (boundsmode == BoundsShaderMode.Box && !geometryOnly)
            {
                if ((dist < renderboundsmaxdist))
                {
                    MapBox mb = new MapBox();
                    mb.CamRelPos = camrel;
                    mb.BBMin = arche.BBMin;
                    mb.BBMax = arche.BBMax;
                    mb.Orientation = orientation;
                    mb.Scale = scale;
                    BoundingBoxes.Add(mb);
                }
            }



            bool res = false;
            if (rndbl == null)
            {
                var drawable = gameFileCache.TryGetDrawable(arche);
                rndbl = TryGetRenderable(arche, drawable);
            }

            if (rndbl != null)
            {
                if (animClip != null)
                {
                    rndbl.ClipMapEntry = animClip;
                    rndbl.ClipDict = animClip.Clip?.Ycd;
                    rndbl.LoopWorldAnimation = false;
                    rndbl.HasAnims = true;
                }


                res = RenderRenderable(rndbl, arche, entity);


                //fragments have extra drawables! need to render those too... TODO: handle fragments properly...
                FragDrawable? fd = rndbl.Key as FragDrawable;
                if (fd != null)
                {
                    var frag = fd.OwnerFragment;
                    if ((frag != null) && (frag.DrawableCloth != null)) //cloth...
                    {
                        rndbl = TryGetRenderable(arche, frag.DrawableCloth);
                        if (rndbl != null)
                        {
                            withoutParts = false; //those are of the main model
                            if (shaders.WorldKey is not (GpuWorld.KeyBefore or GpuWorld.KeyAfter))
                            {
                                shaders.WorldKey++;
                            }
                            bool res2 = RenderRenderable(rndbl, arche, entity);
                            res = res || res2;
                        }
                    }
                }
            }


            return res;
        }

        public bool RenderDrawable(rmcDrawable? drawable, Archetype? arche, YmapEntityDef? entity, uint txdHash = 0, TextureDictionary? txdExtra = null, Texture? diffOverride = null, ClipMapEntry? animClip = null, ClothInstance? cloth = null, Expression? expr = null, ClipMapEntry? faceClip = null, ClipMapEntry? blendClip = null, float animationBlend = 0.0f, double blendAnimationTime = double.NaN)
        {
            //enqueue a single drawable for rendering.

            if (drawable == null)
                return false;

            var rndbl = TryGetRenderable(arche, drawable, txdHash, txdExtra, diffOverride);
            if (rndbl == null)
                return false;

            if (animClip != null)
            {
                rndbl.ClipMapEntry = animClip;
                rndbl.ClipDict = animClip.Clip?.Ycd;
                rndbl.LoopWorldAnimation = false;
                rndbl.HasAnims = true;
            }
            else if ((arche == null) && (rndbl.ClipMapEntry != null))
            {
                rndbl.ClipMapEntry = null;
                rndbl.ClipDict = null;
                rndbl.HasAnims = false;
                rndbl.ResetBoneTransforms();
            }

            rndbl.Cloth = cloth;
            // The conditional-opcode correction has been checked against choice_int's merged clips.
            rndbl.Expression = expr;
            rndbl.FaceClip = faceClip;
            rndbl.BlendClipMapEntry = blendClip;
            rndbl.AnimationBlend = animationBlend;
            rndbl.BlendAnimationTime = blendAnimationTime;

            return RenderRenderable(rndbl, arche, entity);
        }

        private uint lastInstanceId;

        //what is drawn just now was found by RenderLodManager.EntityInFrustum, so the GPU may repeat that test
        private bool entityInView;
        private readonly HashSet<YmapEntityDef> entitiesOutOfView = new(); //that nobody tested, or that may be out of view

        private bool RenderRenderable(Renderable? rndbl, Archetype? arche, YmapEntityDef? entity)
        {
            //enqueue a single renderable for rendering.

            if (rndbl == null || !rndbl.IsLoaded) return false;


            if (RenderedDrawablesListEnable && !geometryOnly) //for later hit tests
            {
                var rd = new RenderedDrawable();
                rd.Drawable = rndbl.Key;
                rd.Archetype = arche;
                rd.Entity = entity;
                RenderedDrawables.Add(rd);
            }

            bool isselected = SelectionFlagsTestAll || (rndbl.Key == SelectedDrawable);

            Vector3 camrel = -camera.Position;
            Vector3 position = Vector3.Zero;
            Vector3 scale = Vector3.One;
            Quaternion orientation = Quaternion.Identity;
            uint tintPaletteIndex = 0;
            Vector3 bbmin = (arche != null) ? arche.BBMin : rndbl.Key.BoundingBoxMin;
            Vector3 bbmax = (arche != null) ? arche.BBMax : rndbl.Key.BoundingBoxMax;
            Vector3 bscen = (arche != null) ? arche.BSCenter : rndbl.Key.CullSphereCenter;
            float radius = (arche != null) ? arche.BSRadius : rndbl.Key.CullSphereRadius;
            float distance = 0;// (camrel + bscen).Length();

            if (entity != null)
            {
                position = entity.Position;
                scale = entity.Scale;
                orientation = entity.Orientation;
                tintPaletteIndex = entity._CEntityDef.tintValue;
                bbmin = entity.BBMin;
                bbmax = entity.BBMax;
                bscen = entity.BSCenter;
                camrel += position;
                //worked out here, as LodManager only writes entity.Distance where it needs one to choose a LOD
                distance = MapViewEnabled ? (camera.OrthographicSize / MapViewDetail) : camrel.Length();
            }
            else
            {
                distance = (camrel + bscen).Length();
            }


            //bool usehdtxd = renderhdtextures && ((dist - bsrad) <= arche._BaseArchetypeDef.hdTextureDist);
            //var usehdtxd = false;
            //if ((arch != null) && (renderhdtextures))
            //{
            //    usehdtxd = ((ent.Distance - arch.BSRadius) <= arch._BaseArchetypeDef.hdTextureDist);
            //}



            if (rndbl.HasAnims && !geometryOnly)
            {
                rndbl.UpdateAnims(currentRealTime);
            }
            if (rndbl.Cloth != null && !geometryOnly)
            {
                rndbl.Cloth.Update(currentRealTime);
            }



            if (RendersDrawableBounds && !geometryOnly)
            {
                if ((entity == null) || ((entity._CEntityDef.flags & 4) == 0)) //skip if entity embedded collisions disabled
                {
                    gtaDrawable? sdrawable = rndbl.Key as gtaDrawable;
                    if ((sdrawable != null) && (sdrawable.PhBound != null))
                    {
                        RenderCollisionMesh(sdrawable.PhBound, entity);
                    }
                    FragDrawable? fdrawable = rndbl.Key as FragDrawable;
                    if (fdrawable != null)
                    {
                        if (fdrawable.Bound != null)
                        {
                            RenderCollisionMesh(fdrawable.Bound, entity);
                        }
                        var fbound = fdrawable.OwnerFragment?.PhysicsLODGroup?.PhysicsLOD1?.Bound;
                        if (fbound != null)
                        {
                            RenderCollisionMesh(fbound, entity);//TODO: these probably have extra transforms..!
                        }
                    }
                }
            }
            if (renderskeletons && rndbl.HasSkeleton && !geometryOnly)
            {
                RenderSkeleton(rndbl, entity);
            }

            if (renderlights && shaders.deferred && (rndbl.Lights != null) && !geometryOnly)
            {
                entity?.EnsureLights(rndbl.Key);



                //reinit lights when added/removed from editor
                var dd = rndbl.Key as gtaDrawable;
                var fd = rndbl.Key as FragDrawable;
                var lights = dd?.Lights?.data_items;
                if ((lights == null) && (fd?.OwnerFragment is { } ownerFragment) && (ownerFragment.Drawable == fd))
                {
                    lights = ownerFragment.LightAttributes.data_items;
                }
                if ((lights != null) && (lights.Length != rndbl.Lights.Length))
                {
                    rndbl.InitLights(lights);
                }


                var linst = new RenderableLightInst();
                for (int i = 0; i < rndbl.Lights.Length; i++)
                {
                    var rndlight = rndbl.Lights[i];
                    var light = rndlight.OwnerLight;

                    if (light?.UpdateRenderable == true)
                    {
                        rndlight.Init(light);
                        light.UpdateRenderable = false;
                    }

                    linst.EntityPosition = position;
                    linst.EntityRotation = orientation;
                    linst.Light = rndlight;
                    shaders.Enqueue(ref linst);
                }
            }


            bool retval = true;// false;
            if ((rndbl.AllTexturesLoaded || !waitforchildrentoload))
            {
                RenderableGeometryInst rginst = new RenderableGeometryInst();
                rginst.Inst.Renderable = rndbl;
                rginst.Inst.CamRel = camrel;
                rginst.Inst.Position = position;
                rginst.Inst.Scale = scale;
                rginst.Inst.Orientation = orientation;
                rginst.Inst.TintPaletteIndex = tintPaletteIndex;
                rginst.Inst.BBMin = bbmin;
                rginst.Inst.BBMax = bbmax;
                rginst.Inst.BSCenter = bscen;
                rginst.Inst.Radius = radius;
                rginst.Inst.Distance = distance;
                // MLO walls and ceilings must occlude exterior sun/moon light too.
                rginst.Inst.CastShadow = true;
                rginst.Inst.IsInterior = entity?.MloParent != null;
                rginst.Inst.AmbientScale = InteriorLighting.GetAmbientScale(arche, entity, weather.TimecycleMods?.Dict);
                if (++lastInstanceId == 0)
                {
                    lastInstanceId = 1; //0 means no id
                }
                rginst.Inst.InstanceId = lastInstanceId;
                //what is selected can be drawn in part, and with all its models
                rginst.Inst.GpuInstance = (!isselected && (entity != null)) ? shaders.Submit(entity, rginst.Inst, entityInView) : null;

                RenderableModel[] models = isselected ? rndbl.AllModels : rndbl.HDModels;

                for (int mi = 0; mi < models.Length; mi++)
                {
                    var model = models[mi];

                    if (isselected)
                    {
                        if (model.DrawableModel != null && SelectionModelDrawFlags.ContainsKey(model.DrawableModel))
                        { continue; } //filter out models in selected item that aren't flagged for drawing.
                    }

                    if (!RenderIsModelFinalRender(model) && !renderproxies)
                    { continue; } //filter out reflection proxy models...

                    for (int gi = 0; gi < model.Geometries.Length; gi++)
                    {
                        var geom = model.Geometries[gi];
                        var dgeom = geom.DrawableGeom;
                        if (dgeom == null) continue;

                        if (dgeom.UpdateRenderableParameters) //when edited by material editor
                        {
                            geom.Init(dgeom);
                            dgeom.UpdateRenderableParameters = false;
                        }

                        if (isselected)
                        {
                            if (geom.disableRendering || SelectionGeometryDrawFlags.ContainsKey(dgeom))
                            { continue; } //filter out geometries in selected item that aren't flagged for drawing.
                        }
                        else
                        {
                            if (geom.disableRendering)
                            { continue; } //filter out certain geometries like certain hair parts that shouldn't render by default
                        }

                        if (withoutParts && (geom.GpuMesh is { IsPart: true }))
                        { continue; } //the GPU draws it if it is in view

                        rginst.Geom = geom;

                        shaders.Enqueue(ref rginst);
                    }
                }
            }
            else
            {
                retval = false;
            }
            return retval;
        }




        public void RenderCar(Vector3 pos, Quaternion ori, MetaHash modelHash, MetaHash modelSetHash, bool valign = false)
        {

            uint carhash = modelHash;
            if ((carhash == 0) && (modelSetHash != 0))
            {
                //find the pop group... and choose a vehicle..
                var stypes = Scenarios.TryGetScenarioTypes();
                if (stypes != null)
                {
                    var modelset = stypes.GetVehicleModelSet(modelSetHash);
                    if ((modelset != null) && (modelset.Models != null) && (modelset.Models.Length > 0))
                    {
                        carhash = JenkHash.GenHash(modelset.Models[0].NameLower);
                    }
                }
            }
            if (carhash == 0) carhash = 418536135; //"infernus"

            var caryft = gameFileCache.GetYft(carhash);
            if ((caryft != null) && (caryft.Loaded) && (caryft.Fragment != null))
            {
                if (valign)
                {
                    float minz = caryft.Fragment.PhysicsLODGroup?.PhysicsLOD1?.Bound?.BoxMin.Z ?? 0.0f;
                    pos.Z -= minz;
                }

                SelectedCarGenEntity.SetPosition(pos);
                SelectedCarGenEntity.SetOrientation(ori);

                RenderFragment(null, SelectedCarGenEntity, caryft.Fragment, carhash);
            }
        }

        public void RenderScenarioNode(ScenarioNode? node)
        {
            if (node == null) return;

            var vpoint = node.MyPoint ?? node.ClusterMyPoint;

            // Skip vehicle scenarios - they're rendered differently when selected
            if ((vpoint != null) && (vpoint?.Type?.IsVehicle ?? false))
            {
                return;
            }

            // Render as ped model
            var pedhash = (uint)0;
            var modelSetHash = vpoint?.ModelSet?.NameHash ?? 0;

            if ((modelSetHash != 0) && (modelSetHash != 493038497)) // "none"
            {
                // Get ped model from the model set
                var stypes = Scenarios.TryGetScenarioTypes();
                if (stypes != null)
                {
                    var modelset = stypes.GetPedModelSet(modelSetHash);
                    if ((modelset != null) && (modelset.Models != null) && (modelset.Models.Length > 0))
                    {
                        pedhash = JenkHash.GenHash(modelset.Models[0].NameLower);
                    }
                }
            }

            // Default to mp_m_freemode_01 if no model found
            if (pedhash == 0)
            {
                pedhash = JenkHash.GenHash("mp_m_freemode_01");
            }

            RenderScenarioPed(node.Position, node.Orientation, pedhash, vpoint);
        }

        public void RenderScenarioPed(Vector3 pos, Quaternion ori, MetaHash pedHash, MCScenarioPoint? point = null)
        {
            if (pedHash == 0)
            {
                pedHash = JenkHash.GenHash("mp_m_freemode_01");
            }

            // Get or create cached ped
            Ped? ped = null;
            if (!ScenarioPeds.TryGetValue(pedHash, out ped))
            {
                ped = new Ped();
                ped.Init(pedHash, gameFileCache);

                // Load default components for the ped
                if (ped.Ymt != null)
                {
                    ped.LoadDefaultComponents(gameFileCache);
                }

                ScenarioPeds[pedHash] = ped;
            }

            if (ped?.Yft != null)
            {
                // Load animation based on scenario type
                ClipMapEntry? animClip = null;

                // Try to get animation from ped's default clip dict first (idle animation)
                if (ped.Ycd?.ClipMapEntries != null)
                {
                    var idleHash = JenkHash.GenHash("idle");
                    animClip = ped.Ycd.ClipMapEntries.FirstOrDefault(c =>
                        c.Clip != null && c.Hash == idleHash);

                    if (animClip == null)
                    {
                        animClip = ped.Ycd.ClipMapEntries.FirstOrDefault(c => c.Clip != null);
                    }
                }

                // Try to load scenario-specific animation
                string? scenarioTypeName = null;
                string? clipDictName = null;

                if (point?.Type != null)
                {
                    var stypes = Scenarios.TryGetScenarioTypes();
                    List<string>? clipSetNames = null;

                    // Get the scenario type name for sitting detection
                    scenarioTypeName = JenkIndex.TryGetString(point.Type.NameHash);

                    // Check if this is a ScenarioTypePlayAnims with direct BaseAnimClipSets
                    if (!point.Type.IsGroup && point.Type.Type is ScenarioTypePlayAnims playAnimsType && playAnimsType.BaseAnimClipSets != null && playAnimsType.BaseAnimClipSets.Count > 0)
                    {
                        clipSetNames = playAnimsType.BaseAnimClipSets;
                    }
                    // Otherwise try ConditionalAnimsGroup
                    else
                    {
                        var animGroupHash = point.Type.ConditionalAnimsGroupHash;
                        if (animGroupHash != 0 && stypes != null)
                        {
                            var animGroup = stypes.GetAnimGroup(animGroupHash);
                            if (animGroup?.BaseAnimClipSets != null && animGroup.BaseAnimClipSets.Count > 0)
                            {
                                clipSetNames = animGroup.BaseAnimClipSets;
                            }
                        }
                    }

                    if (clipSetNames != null && clipSetNames.Count > 0 && stypes != null)
                    {
                        // Use the first base animation clipset
                        var clipSetName = clipSetNames[0];
                        var clipSetHash = JenkHash.GenHashLowerInvariant(clipSetName);

                        // Look up the actual clipDictionaryName from clip_sets.ymt
                        clipDictName = stypes.GetClipSet(clipSetHash);

                        if (!string.IsNullOrEmpty(clipDictName))
                        {
                            var ycdHash = JenkHash.GenHashLowerInvariant(clipDictName);
                            var ycd = gameFileCache.GetYcd(ycdHash);

                            if ((ycd != null) && (ycd.Loaded) && (ycd.ClipMapEntries != null))
                            {
                                // Try to find a "base" clip or use the first available clip
                                var baseHash = JenkHash.GenHash("base");
                                var scenarioClip = ycd.ClipMapEntries.FirstOrDefault(c =>
                                    c.Clip != null && c.Hash == baseHash);

                                if (scenarioClip == null)
                                {
                                    scenarioClip = ycd.ClipMapEntries.FirstOrDefault(c => c.Clip != null);
                                }

                                if (scenarioClip != null)
                                {
                                    animClip = scenarioClip;
                                }
                            }
                        }
                    }
                }

                // Align ped to ground
                float minz = ped.Yft.Fragment?.PhysicsLODGroup?.PhysicsLOD1?.Bound?.BoxMin.Z ?? 0.0f;
                pos.Z -= minz;

                // Offset ped up by 1 meter, unless they're sitting or an animal
                bool skipOffset = false;

                // Check model set for animal
                if (point?.ModelSet != null)
                {
                    var modelSetName = JenkIndex.TryGetString(point.ModelSet.NameHash);
                    if (!string.IsNullOrEmpty(modelSetName))
                    {
                        var modelSetLower = modelSetName.ToLowerInvariant();
                        if (modelSetLower.Contains("animal") || modelSetLower.Contains("bird"))
                        {
                            skipOffset = true;
                        }
                    }
                }

                // Check scenario type name for sitting
                if (!skipOffset && !string.IsNullOrEmpty(scenarioTypeName))
                {
                    var scenarioLower = scenarioTypeName.ToLowerInvariant();
                    skipOffset = scenarioLower.Contains("sit") || scenarioLower.Contains("seat");
                }

                // Check clip dictionary name for sitting
                if (!skipOffset && !string.IsNullOrEmpty(clipDictName))
                {
                    var clipDictLower = clipDictName.ToLowerInvariant();
                    skipOffset = clipDictLower.Contains("sit") || clipDictLower.Contains("seat");
                }

                // Check animation clip name for sitting
                if (!skipOffset && animClip != null)
                {
                    var animName = JenkIndex.TryGetString(animClip.Hash)?.ToLowerInvariant() ?? "";
                    skipOffset = animName.Contains("sit") || animName.Contains("seat");
                }

                if (!skipOffset)
                {
                    pos.Z += 1.0f;
                }

                ped.Position = pos;
                ped.Rotation = ori;
                ped.RenderEntity.SetPosition(pos);
                ped.RenderEntity.SetOrientation(ori);

                // Update animation clip
                ped.AnimClip = animClip;

                // Render the ped with all its components and animation
                RenderPed(ped);
            }
        }

        public void RenderVehicle(Vehicle vehicle, ClipMapEntry? animClip = null)
        {

            var yft = vehicle.Yft;
            if ((yft != null) && (yft.Loaded) && (yft.Fragment != null))
            {
                var f = yft.Fragment;
                var txdhash = vehicle.NameHash;

                RenderFragment(null, vehicle.RenderEntity, f, txdhash, animClip);

            }

        }

        public void RenderWeapon(Weapon weapon, ClipMapEntry? animClip = null)
        {
            if (weapon?.Drawable != null)
            {
                var d = weapon.Drawable;
                var txdhash = weapon.NameHash;
                RenderDrawable(d, null, weapon.RenderEntity, txdhash, null, null, animClip);
            }
        }



        public void RenderPed(Ped ped)
        {

            var yft = ped.Yft;// GameFileCache.GetYft(SelectedModelHash);
            if (yft != null)
            {
                if (yft.Loaded)
                {
                    if (yft.Fragment != null)
                    {
                        //var f = yft.Fragment;
                        //var txdhash = 0u;// SelectedVehicleHash;// yft.RpfFileEntry?.ShortNameHash ?? 0;
                        //var namelower = yft.RpfFileEntry?.GetShortNameLower();
                        //Archetype arch = null;// TryGetArchetype(hash);
                        //Renderer.RenderFragment(arch, null, f, txdhash);
                        //seldrwbl = f.Drawable;
                    }
                }


                var vi = ped.Ymt?.VariationInfo;
                if (vi != null)
                {
                    for (int i = 0; i < 12; i++)
                    {
                        RenderPedComponent(ped, i);
                    }
                }

            }

        }

        private void RenderPedComponent(Ped ped, int i)
        {
            //var compData = ped.Ymt?.VariationInfo?.GetComponentData(i);
            var drawable = ped.Drawables[i];
            var texture = ped.Textures[i];
            var cloth = ped.Clothes[i];
            var expr = ped.Expressions[i];

            //if (compData == null) return;
            if (drawable == null) return;

            var td = ped.Ytd?.TextureDict;
            var ac = ped.AnimClip;
            if (ac != null)
            {
                ac.EnableRootMotion = ped.EnableRootMotion;
            }

            var skel = ped.Skeleton;
            if (skel != null)
            {
                if (drawable.SkeletonData == null)
                {
                    // Each component needs its own skinning matrices: later body updates
                    // must not overwrite a facial component before the queued draw.
                    drawable.SkeletonData = skel.Clone();
                    drawable.SkeletonData.BindAnimationSkeleton(skel);
                }
                else if (drawable.SkeletonData != skel)
                {
                    drawable.SkeletonData.BindAnimationSkeleton(skel);
                }
            }


            bool drawFlag = true;
            if (!SelectionDrawableDrawFlags.TryGetValue(drawable, out drawFlag))
            { drawFlag = true; }

            if (drawFlag)
            {
                RenderDrawable(drawable, null, ped.RenderEntity, 0, td, texture, ac, cloth, expr, ped.FaceAnimClip,
                    ped.BlendAnimClip, ped.AnimBlend, ped.BlendAnimTime);
            }


        }


        public void RenderHideEntity(YmapEntityDef ent)
        {
            if (ent == null) return;
            var hash = ent.EntityHash;
            if (hash == 0) return;

            HideEntities[hash] = ent;
        }








        public void RenderCollisionMesh(Bounds? bounds, YmapEntityDef? entity)
        {
            if (bounds == null) return;
            //enqueue a single collision mesh for rendering.

            Vector3 position;
            Vector3 scale;
            Quaternion orientation;
            if (entity != null)
            {
                position = entity.Position;
                scale = entity.Scale;
                orientation = entity.Orientation;
            }
            else
            {
                position = Vector3.Zero;
                scale = Vector3.One;
                orientation = Quaternion.Identity;
            }

            RenderableBoundComposite rndbc = renderableCache.GetRenderableBoundComp(bounds);
            if ((rndbc != null) && rndbc.IsLoaded)
            {
                RenderableBoundGeometryInst rbginst = new RenderableBoundGeometryInst();
                rbginst.Inst.Renderable = rndbc;
                if (rndbc.Geometries != null)
                {
                    foreach (var geom in rndbc.Geometries)
                    {
                        if (geom == null) continue;
                        rbginst.Geom = geom;
                        
                        var pos = position;
                        var ori = orientation;
                        var sca = scale;
                        if (geom.Bound is BoundGeometry bgeom)
                        {
                            var rmat = bgeom.Transform;
                            sca = scale * rmat.ScaleVector;
                            pos = position + orientation.Multiply(rmat.TranslationVector);
                            rmat.TranslationVector = Vector3.Zero;
                            ori = orientation * Quaternion.RotationMatrix(rmat);
                        }
                        rbginst.Inst.Position = pos + ori.Multiply(geom.CenterGeom * sca);
                        rbginst.Inst.Orientation = ori;
                        rbginst.Inst.Scale = sca;
                        rbginst.Inst.CamRel = rbginst.Inst.Position - camera.Position;
                        shaders.Enqueue(ref rbginst);
                    }
                }

                if (RenderedBoundCompsListEnable) //for later hit tests
                {
                    var rb = new RenderedBoundComposite();
                    rb.BoundComp = rndbc;
                    rb.Entity = entity;
                    RenderedBoundComps.Add(rb);
                }
            }

        }







        internal Renderable? TryGetRenderable(Archetype? arche, rmcDrawable? drawable, uint txdHash = 0, TextureDictionary? txdExtra = null, Texture? diffOverride = null)
        {
            if (drawable == null) return null;
            //BUG: only last texdict used!! needs to cache textures per archetype........
            //(but is it possible to have the same drawable with different archetypes?)
            MetaHash texDict = txdHash;
            //uint texDictOrig = txdHash;
            uint clipDict = 0;

            if (arche != null)
            {
                texDict = arche.TextureDict.Hash;
                clipDict = arche.ClipDict.Hash;

                //texDictOrig = texDict;
                //if (hdtxd)
                //{
                //    texDict = gameFileCache.TryGetHDTextureHash(texDict);
                //}
            }


            Renderable rndbl = renderableCache.GetRenderable(drawable);
            if (rndbl == null) return null;

            if ((clipDict != 0) && (rndbl.ClipDict == null))
            {
                var ycd = gameFileCache.GetYcd(clipDict);
                if ((ycd != null) && (ycd.Loaded))
                {
                    rndbl.ClipDict = ycd;
                    rndbl.LoopWorldAnimation = true;
                    MetaHash ahash = arche?.Hash ?? 0;
                    if (ycd.ClipMap.TryGetValue(ahash, out rndbl.ClipMapEntry)) rndbl.HasAnims = true;

                    foreach (var model in rndbl.HDModels)
                    {
                        if (model == null) continue;
                        foreach (var geom in model.Geometries)
                        {
                            if (geom == null) continue;
                            if (geom.globalAnimUVEnable && geom.DrawableGeom != null)
                            {
                                uint cmeindex = geom.DrawableGeom.ShaderID + 1u;
                                MetaHash cmehash = ahash + cmeindex; //this goes to at least uv5! (from uv0) - see hw1_09.ycd
                                if (ycd.ClipMap.TryGetValue(cmehash, out geom.ClipMapEntryUV)) rndbl.HasAnims = true;
                            }
                        }
                    }
                }
            }


            var extraTexDict = (drawable.Owner as YptFile)?.PtfxList?.TextureDictionary;
            if (extraTexDict == null) extraTexDict = txdExtra;

            var projectTextureVersion = gameFileCache.ProjectTextureVersion;
            if (rndbl.ProjectTextureVersion != projectTextureVersion)
            {
                rndbl.SDtxds = null;
                rndbl.HDtxds = null;
                rndbl.ProjectTextureVersion = projectTextureVersion;
            }
            bool cacheSD = (rndbl.SDtxds == null);
            bool cacheHD = renderhdtextures && (rndbl.HDtxds == null);
            if (cacheSD || cacheHD)
            {
                //cache the txd hierarchies for this renderable
                tryGetRenderableSDtxds.Clear();
                tryGetRenderableHDtxds.Clear();
                if (cacheHD && (arche != null)) //try get HD txd for the asset
                {
                    MetaHash hdtxd = gameFileCache.TryGetHDTextureHash(arche._BaseArchetypeDef.assetName);
                    if (hdtxd != arche._BaseArchetypeDef.assetName)
                    {
                        var asshdytd = gameFileCache.GetYtd(hdtxd);
                        if (asshdytd != null)
                        {
                            tryGetRenderableHDtxds.Add(asshdytd);
                        }
                    }
                }
                if (texDict != 0)
                {
                    if (cacheSD)
                    {
                        var txdytd = gameFileCache.GetYtd(texDict);
                        if (txdytd != null)
                        {
                            tryGetRenderableSDtxds.Add(txdytd);
                        }
                    }
                    if (cacheHD)
                    {
                        MetaHash hdtxd = gameFileCache.TryGetHDTextureHash(texDict);
                        if (hdtxd != texDict)
                        {
                            var txdhdytd = gameFileCache.GetYtd(hdtxd);
                            if (txdhdytd != null)
                            {
                                tryGetRenderableHDtxds.Add(txdhdytd);
                            }
                        }
                    }
                    MetaHash ptxdname = gameFileCache.TryGetParentYtdHash(texDict);
                    tryGetRenderableTxdHashes.Clear();
                    tryGetRenderableTxdHashes.Add(texDict);
                    while (ptxdname != 0 && tryGetRenderableTxdHashes.Add(ptxdname)) //look for parent HD txds
                    {
                        if (cacheSD)
                        {
                            var pytd = gameFileCache.GetYtd(ptxdname);
                            if (pytd != null)
                            {
                                tryGetRenderableSDtxds.Add(pytd);
                            }
                        }
                        if (cacheHD)
                        {
                            MetaHash phdtxdname = gameFileCache.TryGetHDTextureHash(ptxdname);
                            if (phdtxdname != ptxdname)
                            {
                                var phdytd = gameFileCache.GetYtd(phdtxdname);
                                if (phdytd != null)
                                {
                                    tryGetRenderableHDtxds.Add(phdytd);
                                }
                            }
                        }
                        ptxdname = gameFileCache.TryGetParentYtdHash(ptxdname);
                    }
                }
                if (cacheSD) rndbl.SDtxds = tryGetRenderableSDtxds.ToArray();
                if (cacheHD) rndbl.HDtxds = tryGetRenderableHDtxds.ToArray();
            }





            bool alltexsloaded = true;


            for (int mi = 0; mi < rndbl.AllModels.Length; mi++)
            {
                var model = rndbl.AllModels[mi];

                if (!RenderIsModelFinalRender(model) && !renderproxies)
                {
                    continue; //filter out reflection proxy models...
                }


                foreach (var geom in model.Geometries)
                {
                    if (geom.Textures != null)
                    {
                        for (int i = 0; i < geom.Textures.Length; i++)
                        {
                            if (diffOverride != null)
                            {
                                var texParamHash = (i < geom.TextureParamHashes?.Length) ? geom.TextureParamHashes[i] : 0;
                                if (texParamHash == ShaderParamNames.DiffuseSampler)
                                {
                                    geom.Textures[i] = diffOverride;
                                }
                            }

                            var tex = geom.Textures[i];
                            var ttex = tex as Texture;
                            Texture? dtex = null;
                            RenderableTexture? rdtex = null;
                            if ((tex != null) && (ttex == null))
                            {
                                //TextureRef means this RenderableTexture needs to be loaded from texture dict...
                                if (extraTexDict != null) //for ypt files, first try the embedded tex dict..
                                {
                                    dtex = extraTexDict.Lookup(tex.NameHash);
                                }

                                if (dtex == null) //else //if (texDict != 0)
                                {
                                    bool waitingforload = false;
                                    if (rndbl.SDtxds != null)
                                    {
                                        //check the SD texture hierarchy
                                        for (int j = 0; j < rndbl.SDtxds.Length; j++)
                                        {
                                            var txd = rndbl.SDtxds[j];
                                            if (txd.Loaded)
                                            {
                                                dtex = txd.TextureDict?.Lookup(tex.NameHash);
                                            }
                                            else
                                            {
                                                //keep trying to load it - sometimes requests can get lost (!). Store what
                                                //the cache hands back: if this one was evicted before loading it will never
                                                //load, and holding it keeps AllTexturesLoaded false forever, which hides
                                                //the entity and pins its LOD until the whole renderable is unloaded.
                                                // Cache admission can fail before Key is assigned. The file
                                                // entry still identifies the dictionary we must retry.
                                                var retryHash = txd.Key.Hash != 0 ? txd.Key.Hash : (txd.RpfFileEntry?.ShortNameHash ?? 0);
                                                txd = gameFileCache.GetYtd(retryHash) ?? txd;
                                                rndbl.SDtxds[j] = txd;
                                                waitingforload = true;
                                            }
                                            if (dtex != null) break;
                                        }

                                        if (waitingforload)
                                        {
                                            alltexsloaded = false;
                                        }
                                    }

                                    if ((dtex == null) && (!waitingforload))
                                    {
                                        //not present in dictionary... check already loaded texture dicts... (maybe resident?)
                                        var ytd2 = gameFileCache.TryGetTextureDictForTexture(tex.NameHash);
                                        if (ytd2 != null)
                                        {
                                            if (ytd2.Loaded)
                                            {
                                                if (ytd2.TextureDict != null)
                                                {
                                                    dtex = ytd2.TextureDict.Lookup(tex.NameHash);
                                                }
                                            }
                                            else
                                            {
                                                alltexsloaded = false;
                                            }
                                        }

                                        //else { } //couldn't find texture dict?

                                        if ((dtex == null) && (ytd2 == null))// rndbl.SDtxds.Length == 0)//texture not found..
                                        {
                                            if (drawable.ShaderGroup?.TextureDictionary != null)//check any embedded texdict
                                            {
                                                dtex = drawable.ShaderGroup.TextureDictionary.Lookup(tex.NameHash);
                                                if (dtex != null)
                                                { } //this shouldn't really happen as embedded textures should already be loaded! (not as TextureRef)
                                            }
                                        }
                                    }
                                }

                                if (dtex != null)
                                {
                                    geom.Textures[i] = dtex; //cache it for next time to avoid the lookup...
                                    ttex = dtex;
                                }
                            }


                            if (ttex != null) //ensure renderable texture
                            {
                                rdtex = renderableCache.GetRenderableTexture(ttex, geom.RenderableTextures[i]);
                            }

                            //if ((rdtex != null) && (rdtex.IsLoaded == false))
                            //{
                            //    alltexsloaded = false;
                            //}


                            if (geom.RenderableTextures[i] != rdtex)
                            {
                                geom.RenderableTextures[i] = rdtex;
                                geom.Changed();
                            }



                            RenderableTexture? rhdtex = null;
                            if (renderhdtextures && tex != null)
                            {
                                Texture? hdtex = geom.TexturesHD[i];
                                if (hdtex == null)
                                {
                                    //look for a replacement HD texture...
                                    if (rndbl.HDtxds != null)
                                    {
                                        for (int j = 0; j < rndbl.HDtxds.Length; j++)
                                        {
                                            var txd = rndbl.HDtxds[j];
                                            if (txd.Loaded)
                                            {
                                                hdtex = txd.TextureDict?.Lookup(tex.NameHash);
                                            }
                                            else
                                            {
                                                var retryHash = txd.Key.Hash != 0 ? txd.Key.Hash : (txd.RpfFileEntry?.ShortNameHash ?? 0);
                                                txd = gameFileCache.GetYtd(retryHash) ?? txd;//as above - don't hold a dead reference
                                                rndbl.HDtxds[j] = txd;
                                            }
                                            if (hdtex != null) break;
                                        }
                                    }
                                    if (hdtex != null)
                                    {
                                        geom.TexturesHD[i] = hdtex;
                                    }
                                }
                                if (hdtex != null)
                                {
                                    rhdtex = renderableCache.GetRenderableTexture(hdtex, geom.RenderableTexturesHD[i]);
                                }
                            }
                            if (geom.RenderableTexturesHD[i] != rhdtex)
                            {
                                geom.RenderableTexturesHD[i] = rhdtex;
                                geom.Changed();
                            }

                        }
                    }
                }
            }


            foreach (var light in rndbl.Lights)
            {
                //projected light textures come from the entity's txd hierarchy, same as the drawable's own textures
                if (light.TextureHash == 0) continue;
                if (light.ProjectedTexture == null)
                {
                    var hash = light.TextureHash.Hash;
                    light.ProjectedTexture = drawable.ShaderGroup?.TextureDictionary?.Lookup(hash);
                    light.ProjectedTexture ??= extraTexDict?.Lookup(hash);
                    if ((light.ProjectedTexture == null) && (rndbl.SDtxds != null))
                    {
                        for (int j = 0; j < rndbl.SDtxds.Length; j++)
                        {
                            var txd = rndbl.SDtxds[j];
                            if (!txd.Loaded)
                            {
                                var retryHash = txd.Key.Hash != 0 ? txd.Key.Hash : (txd.RpfFileEntry?.ShortNameHash ?? 0);
                                txd = gameFileCache.GetYtd(retryHash) ?? txd;
                                rndbl.SDtxds[j] = txd;
                            }
                            light.ProjectedTexture = txd.Loaded ? txd.TextureDict?.Lookup(hash) : null;
                            if (light.ProjectedTexture != null) break;
                        }
                    }
                    if (light.ProjectedTexture == null)
                    {
                        var ytd = gameFileCache.TryGetTextureDictForTexture(hash);
                        light.ProjectedTexture = ((ytd != null) && ytd.Loaded) ? ytd.TextureDict?.Lookup(hash) : null;
                    }
                }
                light.RenderableProjectedTexture = (light.ProjectedTexture != null) ? renderableCache.GetRenderableTexture(light.ProjectedTexture) : null;
            }


            rndbl.AllTexturesLoaded = alltexsloaded;


            return rndbl;
        }




    }


    public struct RenderedDrawable
    {
        public rmcDrawable Drawable;
        public Archetype? Archetype;
        public YmapEntityDef? Entity;
    }
    public struct RenderedBoundComposite
    {
        public RenderableBoundComposite BoundComp;
        public YmapEntityDef? Entity;
    }

    public struct RenderSkeletonItem
    {
        public Renderable Renderable;
        public YmapEntityDef? Entity;
    }



    public enum WorldRenderMode
    {
        Default = 0,
        SingleTexture = 1,
        VertexNormals = 2,
        VertexTangents = 3,
        VertexColour = 4,
        TextureCoord = 5,
    }

























    public class RenderLodManager
    {
        public rage__eLodType MaxLOD = rage__eLodType.LODTYPES_DEPTH_ORPHANHD;
        public float LodDistMult = 1.0f;
        public bool MapViewEnabled = false;
        public float MapViewDist = 1.0f;
        public bool ShowScriptedYmaps = true;
        public bool HDLightsEnabled = true;
        public bool LODLightsEnabled = true;

        public Camera? Camera;
        public Vector3 Position = Vector3.Zero;

        public Dictionary<MetaHash, YmapFile> CurrentYmaps = new Dictionary<MetaHash, YmapFile>();
        private List<MetaHash> RemoveYmaps = new List<MetaHash>();
        private HashSet<YmapFile> RemoveYmapsSet = new HashSet<YmapFile>();
        public RootEntities RootEntities { get; } = new();
        private readonly List<YmapFile> addedYmaps = new();
        private readonly List<YmapEntityDef> addedRoots = new();

        /// <summary>The same hierarchy for the GPU, or null if there is none.</summary>
        internal WorldTree? Tree
        {
            get => tree;
            set
            {
                if (tree != value)
                {
                    tree = value;
                    tree?.Rebuild(this);
                }
            }
        }
        private WorldTree? tree;

        public List<YmapEntityDef> VisibleLeaves = new List<YmapEntityDef>();
        public List<YmapEntityDef> PrefetchEntities { get; } = new();
        private readonly HashSet<YmapEntityDef> prefetchSet = new();

        public Dictionary<uint, YmapLODLight> LodLightsDict = new Dictionary<uint, YmapLODLight>();
        public HashSet<YmapEntityDef.LightInstance> VisibleLights = new HashSet<YmapEntityDef.LightInstance>();
        public HashSet<YmapEntityDef.LightInstance> VisibleLightsPrev = new HashSet<YmapEntityDef.LightInstance>();
        public HashSet<YmapLODLights> UpdateLodLights = new HashSet<YmapLODLights>();

        public void Update(Dictionary<MetaHash, YmapFile> ymaps, Camera camera, float elapsed)
        {
            UpdateHierarchy(ymaps, camera);
            FindVisible();
            UpdateLights();
        }

        /// <summary>Adds and removes the entities of ymaps that came or went.</summary>
        internal void UpdateHierarchy(Dictionary<MetaHash, YmapFile> ymaps, Camera camera)
        {
            Camera = camera;
            Position = camera.Position;

            RemoveYmaps.Clear();
            RemoveYmapsSet.Clear();
            foreach (var kvp in CurrentYmaps)
            {
                // The old parent may already have left CurrentYmaps while an ancestor
                // was unavailable. Compare the incoming instance as well as removals,
                // otherwise ConnectToParent changes pointers without rebuilding the tree.
                var parentHash = kvp.Value._CMapData.parent;
                bool parentChanged = parentHash != 0 &&
                    (!ymaps.TryGetValue(parentHash, out var parent) || kvp.Value.Parent != parent);
                YmapFile? ymap = null;
                if (!ymaps.TryGetValue(kvp.Key, out ymap) || (ymap != kvp.Value) || (ymap.IsScripted && !ShowScriptedYmaps) || (ymap.LodManagerUpdate) || parentChanged)
                {
                    RemoveYmaps.Add(kvp.Key);
                    RemoveYmapsSet.Add(kvp.Value);
                }
            }
            bool remExpanded = true;//also remove+re-add ymaps whose parent (chain) is being removed, to rebuild cross-ymap LOD links
            while (remExpanded)
            {
                remExpanded = false;
                foreach (var kvp in CurrentYmaps)
                {
                    if (RemoveYmapsSet.Contains(kvp.Value)) continue;
                    if ((kvp.Value.Parent != null) && RemoveYmapsSet.Contains(kvp.Value.Parent))
                    {
                        RemoveYmaps.Add(kvp.Key);
                        RemoveYmapsSet.Add(kvp.Value);
                        remExpanded = true;
                    }
                }
            }
            foreach (var remYmap in RemoveYmaps)
            {
                var ymap = CurrentYmaps[remYmap];
                CurrentYmaps.Remove(remYmap);
                var remEnts = ymap.LodManagerOldEntities ?? ymap.AllEntities;
                if (remEnts != null)    // remove this ymap's entities from the tree.....
                {
                    for (int i = 0; i < remEnts.Length; i++)
                    {
                        var ent = remEnts[i];
                        RootEntities.Remove(ent);
                        tree?.Remove(ent);
                        ent.LodManagerChildren?.Clear();
                        ent.LodManagerChildren = null;
                        ent.LodManagerRenderable = null;
                        lodChildPending.Remove(ent);
                        if ((ent.Parent != null) && (ent.Parent.Ymap != ymap))
                        {
                            ent.Parent.LodManagerRemoveChild(ent);
                        }
                    }
                }
                var remLodLights = ymap.LODLights?.LodLights;
                if (remLodLights != null)
                {
                    for (int i = 0; i < remLodLights.Length; i++)
                    {
                        LodLightsDict.Remove(remLodLights[i].Hash);
                    }
                }
                ymap.LodManagerUpdate = false;
                ymap.LodManagerOldEntities = null;
            }
            // Detach the old hierarchy before changing entity parent references.
            foreach (var kvp in ymaps)
            {
                var ymap = kvp.Value;
                if (ymap._CMapData.parent != 0) //ensure parent references on ymaps
                {
                    ymaps.TryGetValue(ymap._CMapData.parent, out YmapFile? pymap);
                    if (pymap == null) //skip adding ymaps until parents are available
                    { continue; }
                    if (ymap.Parent != pymap)
                    {
                        ymap.ConnectToParent(pymap);
                    }
                }
            }

            foreach (var kvp in ymaps)
            {
                var ymap = kvp.Value;
                if (ymap.IsScripted && !ShowScriptedYmaps)
                { continue; }
                if ((ymap._CMapData.parent != 0) && !ymaps.ContainsKey(ymap._CMapData.parent)) //cached Parent may refer to an evicted map
                { continue; }
                if (!CurrentYmaps.ContainsKey(kvp.Key))
                {
                    CurrentYmaps.Add(kvp.Key, kvp.Value);
                    if (ymap.AllEntities != null)    // add this ymap's entities to the tree...
                    {
                        for (int i = 0; i < ymap.AllEntities.Length; i++)
                        {
                            var ent = ymap.AllEntities[i];
                            if (ent.Parent != null)
                            {
                                ent.Parent.LodManagerAddChild(ent);
                            }
                            else
                            {
                                RootEntities.Add(ent);
                            }
                        }
                        addedYmaps.Add(ymap);
                    }
                    var addLodLights = ymap.LODLights?.LodLights;
                    if (addLodLights != null)
                    {
                        for (int i = 0; i < addLodLights.Length; i++)
                        {
                            var light = addLodLights[i];
                            LodLightsDict[light.Hash] = light;
                        }
                    }
                }
            }


            if (tree != null)
            {
                // when all children are known, as those of an entity can come from several ymaps
                addedRoots.Clear();
                foreach (var ymap in addedYmaps)
                {
                    addedRoots.AddRange(ymap.AllEntities!.Where(ent => ent.Parent == null));
                }
                tree.AddRoots(addedRoots, RootEntities);
                addedRoots.Clear();
                foreach (var ymap in addedYmaps)
                {
                    foreach (var ent in ymap.AllEntities!)
                    {
                        tree.Add(ent);
                    }
                }
                tree.EndUpdate(this);
            }
            addedYmaps.Clear();
        }

        /// <summary>Picks what is shown, by looking at all entities near the camera.</summary>
        internal void FindVisible()
        {
            ForgetVisible();
            foreach (var ent in RootEntities)
            {
                if (EntityVisibleAtMaxLodLevel(ent))
                {
                    ent.Distance = MapViewEnabled ? MapViewDist : (ent.Position - Position).Length();
                    if (ent.Distance <= (ent.LodDist * LodDistMult))
                    {
                        RecurseAddVisibleLeaves(ent);
                    }
                }
            }
        }

        /// <summary>Instead of <see cref="FindVisible"/>, if somebody else does that.</summary>
        internal void ForgetVisible()
        {
            VisibleLeaves.Clear();
            PrefetchEntities.Clear();
            prefetchSet.Clear();
            VisibleLights.Clear();
        }

        /// <summary>Finds out which LOD lights go on or off, from <see cref="VisibleLights"/>.</summary>
        internal void UpdateLights()
        {
            UpdateLodLights.Clear();
            foreach (var light in VisibleLights)
            {
                if (VisibleLightsPrev.Contains(light) == false)
                {
                    if (LodLightsDict.TryGetValue(light.Hash, out var lodlight))
                    {
                        lodlight.Enabled = false;
                        if (lodlight.LodLights is { } lights) UpdateLodLights.Add(lights);
                    }
                }
            }
            foreach (var light in VisibleLightsPrev)
            {
                if (VisibleLights.Contains(light) == false)
                {
                    if (LodLightsDict.TryGetValue(light.Hash, out var lodlight))
                    {
                        lodlight.Enabled = true;
                        if (lodlight.LodLights is { } lights) UpdateLodLights.Add(lights);
                    }
                }
            }


            var vl = VisibleLights;
            VisibleLights = VisibleLightsPrev;
            VisibleLightsPrev = vl;
        }

        private void RecurseAddVisibleLeaves(YmapEntityDef ent)
        {
            var clist = GetEntityChildren(ent);
            if (clist != null)
            {
                var cnode = clist.First;
                while (cnode != null)
                {
                    RecurseAddVisibleLeaves(cnode.Value);
                    cnode = cnode.Next;
                }
            }
            else
            {
                if (EntityVisible(ent))
                {
                    VisibleLeaves.Add(ent);
                    if (!MapViewEnabled)
                    {
                        // Keep the immediate coarse fallback warm while the detailed model
                        // is visible, and request the next level before crossing its boundary.
                        if (ent.Parent is { } parent && prefetchSet.Add(parent)) PrefetchEntities.Add(parent);
                        if (EntityChildrenVisibleAtMaxLodLevel(ent) && ent.LodManagerChildren is { } children)
                        {
                            float threshold = ent.ChildLodDist * LodDistMult;
                            bool near = (ent.Position - Position).Length() <= threshold + Math.Min(100, Math.Max(10, threshold * 0.2f));
                            foreach (var child in children)
                            {
                                float childThreshold = child.LodDist * LodDistMult;
                                if ((near || Vector3.Distance(child.Position, Position) <= childThreshold + Math.Min(100, Math.Max(10, childThreshold * 0.2f)))
                                    && prefetchSet.Add(child)) PrefetchEntities.Add(child);
                            }
                        }
                    }

                    if (HDLightsEnabled && (ent.Lights != null))
                    {
                        for (int i = 0; i < ent.Lights.Length; i++)
                        {
                            VisibleLights.Add(ent.Lights[i]);
                        }
                    }
                }
            }
        }



        //when each LOD entity was first seen inside its child LOD distance with children still missing (-1 once
        //reported). Reporting on the first frame just catches streaming; a chunk still stuck seconds later is
        //the real fault.
        private readonly Dictionary<YmapEntityDef, long> lodChildPending = [];
        private const long lodChildStuckTime = 5000; //ms

        private LinkedList<YmapEntityDef>? GetEntityChildren(YmapEntityDef ent)
        {
            //get the children list for this entity, if all the hcildren are available, and they are within range
            if (!EntityChildrenVisibleAtMaxLodLevel(ent)) return null;
            var clist = ent.LodManagerChildren;
            CheckChildren(ent);

            // An empty list is left behind when the last streamed child is removed.
            // It cannot replace the parent, even when numChildren is zero in the map.
            if ((clist is { Count: > 0 }) && (clist.Count >= ent._CEntityDef.numChildren))
            {
                if (ent.Parent != null)//already calculated root entities distance
                {
                    ent.Distance = MapViewEnabled ? MapViewDist : (ent.Position - Position).Length();
                }
                if (ent.Distance <= (ent.ChildLodDist * LodDistMult))
                {
                    return clist;
                }
                else
                {
                    var cnode = clist.First;
                    while (cnode != null)
                    {
                        var child = cnode.Value;
                        child.Distance = MapViewEnabled ? MapViewDist : (child.Position - Position).Length();
                        if (child.Distance <= (child.LodDist * LodDistMult))
                        {
                            return clist;
                        }
                        cnode = cnode.Next;
                    }
                }
            }
            return null;
        }

        /// <summary>Reports an entity whose children should be shown and do not arrive.</summary>
        private void CheckChildren(YmapEntityDef ent)
        {
            var clist = ent.LodManagerChildren;

            //A LOD entity only steps aside once every one of its children has registered, so a single child
            //ymap that never connects keeps the whole LOD chunk rendering over the HD geometry. Only a chunk
            //that stays that way while the camera is inside its child LOD distance is actually faulty -
            //anything briefer is just streaming catching up.
            if ((ent._CEntityDef.numChildren == 0) || ((clist?.Count ?? 0) >= ent._CEntityDef.numChildren))
            {
                lodChildPending.Remove(ent);
            }
            else
            {
                var d = MapViewEnabled ? MapViewDist : (ent.Position - Position).Length();
                if (d > (ent.ChildLodDist * LodDistMult))
                {
                    lodChildPending.Remove(ent); //out of range - unconnected children are just normal streaming
                }
                else if (!lodChildPending.TryGetValue(ent, out var pendingSince))
                {
                    lodChildPending[ent] = Environment.TickCount64;
                }
                else if ((pendingSince >= 0) && ((Environment.TickCount64 - pendingSince) >= lodChildStuckTime))
                {
                    lodChildPending[ent] = -1;
                    var ymap = ent.Ymap;
                    var kids = new List<string>();
                    foreach (var kvp in CurrentYmaps)
                    {
                        if (kvp.Value == null || kvp.Value.Parent != ymap) continue;
                        if (kids.Count < 10) kids.Add(kvp.Value.Name);
                        else { kids.Add("..."); break; }
                    }
                    LodDiag.Report(ent.Name + " (in " + (ymap?.Name ?? "?") + ", " + (int)d + "m, childLodDist "
                        + (int)ent.ChildLodDist + ") has " + (clist?.Count ?? 0) + " of its "
                        + ent._CEntityDef.numChildren + " LOD children connected - it renders over the HD geometry"
                        + " until they all do. Child ymaps currently loaded under " + (ymap?.Name ?? "?") + ": "
                        + (kids.Count > 0 ? string.Join(", ", kids) : "NONE"));
                }
            }
        }

        // The same rules for a single entity, without looking at others. GpuWorldPickCS has them as well.

        internal float GetDistance(YmapEntityDef ent)
        {
            return MapViewEnabled ? MapViewDist : (ent.Position - Position).Length();
        }

        /// <summary>Whether something of a root can be shown.</summary>
        internal bool IsIn(YmapEntityDef root)
        {
            return EntityVisibleAtMaxLodLevel(root) && (GetDistance(root) <= (root.LodDist * LodDistMult));
        }

        /// <summary>Whether the children are shown instead of the entity.</summary>
        internal bool IsOpen(YmapEntityDef ent)
        {
            if (!EntityChildrenVisibleAtMaxLodLevel(ent) || (ent.LodManagerChildren is not { Count: > 0 } children) || (children.Count < ent._CEntityDef.numChildren))
            {
                return false;
            }
            if (GetDistance(ent) <= (ent.ChildLodDist * LodDistMult))
            {
                return true;
            }
            foreach (var child in children)
            {
                if (GetDistance(child) <= (child.LodDist * LodDistMult))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether all above the entity show their children.</summary>
        internal bool IsReached(YmapEntityDef ent)
        {
            for (; ent.Parent is { } parent; ent = parent)
            {
                if (!IsOpen(parent))
                {
                    return false;
                }
            }
            return IsIn(ent);
        }

        internal bool IsInView(YmapEntityDef ent)
        {
            return EntityVisible(ent);
        }

        /// <summary>Bits for the levels of which something can be shown, and for those of which the children can be.</summary>
        internal (uint Roots, uint Children) GetLevels()
        {
            uint roots = 0;
            uint children = 0;
            for (var i = 0; i < 16; i++)
            {
                levelProbe._CEntityDef.lodLevel = (rage__eLodType)i;
                roots |= EntityVisibleAtMaxLodLevel(levelProbe) ? 1u << i : 0;
                children |= EntityChildrenVisibleAtMaxLodLevel(levelProbe) ? 1u << i : 0;
            }
            return (roots, children);
        }
        private readonly YmapEntityDef levelProbe = new();

        /// <summary>Looks at some of the entities that lack children, when nobody walks past all of them.</summary>
        internal void CheckIncomplete(List<SceneNode> incomplete, int count)
        {
            foreach (var ent in lodChildPending.Keys) //that are not in the list any more
            {
                if ((ent.LodManagerChildren?.Count ?? 0) >= ent._CEntityDef.numChildren)
                {
                    lodChildPending.Remove(ent);
                }
            }
            for (count = Math.Min(count, incomplete.Count); count > 0; count--)
            {
                nextIncomplete %= incomplete.Count;
                var ent = incomplete[nextIncomplete++].Entity;
                if (EntityChildrenVisibleAtMaxLodLevel(ent) && IsReached(ent))
                {
                    CheckChildren(ent);
                }
                else
                {
                    lodChildPending.Remove(ent);
                }
            }
        }
        private int nextIncomplete;

        private bool EntityVisible(YmapEntityDef ent)
        {
            if (Camera == null) return false;
            if (MapViewEnabled)
            {
                return Camera.ViewFrustum.ContainsAABBNoFrontClipNoOpt(ref ent.BBMin, ref ent.BBMax);
            }
            else
            {
                return EntityInFrustum(Camera, ent);
            }
        }
        internal static bool EntityInFrustum(Camera cam, YmapEntityDef ent)
        {
            //light volumes reach well outside the entity's own box, so keep the entity while any of its lights are in view
            if (cam.ViewFrustum.ContainsAABBNoClip(ref ent.BBCenter, ref ent.BBExtent))
            {
                return true;
            }
            return ent.HasLights && cam.ViewFrustum.ContainsAABBNoClip(ref ent.LightsBBCenter, ref ent.LightsBBExtent);
        }
        private bool EntityVisibleAtMaxLodLevel(YmapEntityDef ent)
        {
            if (MaxLOD != rage__eLodType.LODTYPES_DEPTH_ORPHANHD)
            {
                if ((ent._CEntityDef.lodLevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD) ||
                    (ent._CEntityDef.lodLevel < MaxLOD))
                {
                    return false;
                }
            }
            return true;
        }
        private bool EntityChildrenVisibleAtMaxLodLevel(YmapEntityDef ent)
        {
            if (MaxLOD != rage__eLodType.LODTYPES_DEPTH_ORPHANHD)
            {
                if ((ent._CEntityDef.lodLevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD) ||
                    (ent._CEntityDef.lodLevel <= MaxLOD))
                {
                    return false;
                }
            }
            return true;
        }


    }











}
