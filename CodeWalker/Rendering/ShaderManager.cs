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
using System.Threading.Tasks;

namespace CodeWalker.Rendering
{
    public class ShaderManager
    {
        private DXManager DXMan;

        private int GeometryCount;
        public int RenderedGeometries;

        private Device Device;
        private readonly GpuVarsBuffer<Vector4> entityAmbient;

        public bool wireframe = Settings.Default.Wireframe;
        public bool renderfog = Settings.Default.RenderFog;
        RasterizerState rsSolid;
        RasterizerState rsWireframe;
        RasterizerState rsSolidDblSided;
        RasterizerState rsWireframeDblSided;
        BlendState bsDefault;
        BlendState bsAlpha;
        BlendState bsGrassCoverage;
        BlendState bsHairNormals;
        BlendState bsWaterDepth;
        DepthStencilState dsWaterColour;
        DepthStencilState dsHairMark;
        DepthStencilState dsHairNormals;
        BlendState bsAdd;
        BlendState bsParticleComposite;
        BlendState bsParticleScreen;
        DepthStencilState dsEnabled;
        DepthStencilState dsDisableAll;
        DepthStencilState dsDisableComp;
        DepthStencilState dsDisableWrite;
        DepthStencilState dsDisableWriteRev;



        public DeferredScene? DefScene { get; set; }
        public PostProcessor? HDR { get; set; }
        public BasicShader Basic { get; set; }
        public CableShader Cable { get; set; }
        public WaterShader Water { get; set; }
        public TerrainShader Terrain { get; set; }
        public TreeShader Trees { get; set; }
        public TreesLodShader TreesLod { get; set; }
        public GrassFurShader GrassFur { get; set; }
        public SkydomeShader Skydome { get; set; }
        public CloudsShader Clouds { get; set; }
        public MarkerShader Marker { get; set; }
        public BoundsShader Bounds { get; set; }
        public ShadowShader Shadow { get; set; }
        public DistantLightsShader DistLights { get; set; }
        public PathShader Paths { get; set; }
        public WidgetShader Widgets { get; set; }
        public OutlineShader Outline { get; set; }
        public ParticleShader Particles { get; set; }

        public bool shadows = Settings.Default.Shadows;
        public Shadowmap? Shadowmap { get; set; }

        /// <summary>Draws solid objects and their shadows with commands that the GPU writes. Exists while GpuDriven is on.</summary>
        internal GpuScene? GpuScene { get; set; }
        /// <summary>Set for the world view. Goes off by itself when the GPU path is not available or fails.</summary>
        internal bool GpuDriven { get; set; }
        internal event Action<string>? GpuDrivenFailed;

        /// <summary>
        /// Enqueues the geometries of the world as the CPU picks them. Needed if the GPU was to do that and cannot after all.
        /// </summary>
        internal Action? PickOnCpu;
        /// <summary>Where in the world the next geometries belong, if the GPU picks what is drawn. See <see cref="GpuWorld"/>.</summary>
        internal int WorldKey = GpuWorld.KeyBefore;
        /// <summary>Changes when the batches are removed, and with them their order.</summary>
        internal int BatchVersion;
        private bool keepsKeys; //the geometries of this frame have their places
        private bool passesBegun;
        List<RenderableGeometryInst> shadowcasters = new List<RenderableGeometryInst>();
        List<RenderableGeometryInst> shadowbatch = new List<RenderableGeometryInst>();
        List<ShaderBatch> shadowbatches = new List<ShaderBatch>();
        int shadowcastercount = 0; //total casters rendered

        public bool deferred = Settings.Default.Deferred;
        public bool hdr = Settings.Default.HDR;
        public float hdrLumBlendSpeed = 2.0f;
        private SceneUpscaler? upscaler;
        private readonly MipBiasSamplers mipBiasSamplers;
        private volatile bool upscalerReset;
        public volatile UpscaleMode UpscaleMode; //takes effect from the next frame, as only the render thread may use the upscaler
        public event Action<UpscalerType, bool>? UpscalerFailed; //raised on the render thread, with whether it had been working. The mode is Off again then
        public string UpscalerDescription => (Upscaling ? upscaler?.Description : null) ?? "Off";
        public bool Upscaling { get; private set; } //whether this frame's scene is being rendered for the upscaler
        // When set, overrides the HDR Primary clear colour (the scene backdrop). The particle preview uses a
        // near-black backdrop so the fire reads sharp/high-contrast under HDR instead of washing over a bright sky.
        public Color4? HdrClearColour = null;
        // Per-view HDR bloom toggle. The particle preview turns this OFF: bloom is a 1/8-res wide gaussian tuned
        // for full scenes, and on one bright fire over black it spreads a frame-filling orange halo (the "glow").
        public bool hdrBloom = true;
        // When set, pins HDR exposure (bypasses auto-exposure) to MIDDLE_GRAY/value. The preview pins it so a
        // bright fire on a dark backdrop doesn't crank exposure and blow out. ~0.72 = 1x exposure.
        public float? HdrFixedLuminance = null;
        int Width;
        int Height;

        private bool disposed = false;


        public List<ShaderRenderBucket> RenderBuckets = new List<ShaderRenderBucket>();
        public List<RenderableBoundGeometryInst> RenderBoundGeoms = new List<RenderableBoundGeometryInst>();
        public List<RenderableInstanceBatchInst> RenderInstBatches = new List<RenderableInstanceBatchInst>();
        public List<RenderableLightInst> RenderLights = new List<RenderableLightInst>();
        public List<RenderableLODLights> RenderLODLights = new List<RenderableLODLights>();
        public List<RenderableDistantLODLights> RenderDistLODLights = new List<RenderableDistantLODLights>();
        public List<RenderablePathBatch> RenderPathBatches = new List<RenderablePathBatch>();
        public List<RenderableWaterQuad> RenderWaterQuads = new List<RenderableWaterQuad>();

        public bool AnisotropicFiltering = true;
        public WorldRenderMode RenderMode = WorldRenderMode.Default;
        public int RenderVertexColourIndex = 1;
        public int RenderTextureCoordIndex = 1;
        public int RenderTextureSamplerCoord = 1;
        public ShaderParamNames RenderTextureSampler = ShaderParamNames.DiffuseSampler;
        public double CurrentRealTime = 0;
        public float CurrentElapsedTime = 0;

        private Camera? camera;
        private Camera Camera { get => camera ?? throw new InvalidOperationException("No active render camera."); set => camera = value; }
        public ShaderGlobalLights GlobalLights = new ShaderGlobalLights();
        public bool PathsDepthClip = true;//false;//
        public Vector3? SelectedScenarioNodePosition = null; // Position of selected scenario node to exclude from cube rendering

        private GameFileCache? GameFileCache;
        private RenderableCache? renderableCache;
        private RenderableCache RenderableCache { get => renderableCache ?? throw new InvalidOperationException("Shader textures have not been initialized."); set => renderableCache = value; }


        public long TotalGraphicsMemoryUse
        {
            get
            {
                long u = 0;
                if (DefScene != null)
                {
                    u += DefScene.VramUsage;
                }
                if (HDR != null)
                {
                    u += HDR.VramUsage;
                }
                if (Shadowmap != null)
                {
                    u += Shadowmap.VramUsage;
                }
                if (GpuScene != null)
                {
                    u += GpuScene.MemoryUse;
                }
                return u;
            }
        }


        public ShaderManager(Device device, DXManager dxman)
        {
            Device = device;
            DXMan = dxman;
            entityAmbient = new GpuVarsBuffer<Vector4>(device);
            mipBiasSamplers = new MipBiasSamplers(device);

            //HDR = new PostProcessor(dxman);
            Basic = new BasicShader(device);
            Cable = new CableShader(device);
            Water = new WaterShader(device);
            Terrain = new TerrainShader(device);
            Trees = new TreeShader(device);
            TreesLod = new TreesLodShader(device);
            GrassFur = new GrassFurShader(device);
            Skydome = new SkydomeShader(device);
            Clouds = new CloudsShader(device);
            Marker = new MarkerShader(device);
            Bounds = new BoundsShader(device);
            Shadow = new ShadowShader(device);
            DistLights = new DistantLightsShader(device);
            Paths = new PathShader(device);
            Widgets = new WidgetShader(device);
            Outline = new OutlineShader(device);
            Particles = new ParticleShader(device);

            foreach (var shader in new Shader[] { Basic, Cable, Water, Terrain, Trees, TreesLod, GrassFur })
            {
                shader.MipBias = mipBiasSamplers;
            }


            RasterizerStateDescription rsd = new RasterizerStateDescription()
            {
                CullMode = CullMode.Back,
                DepthBias = 0,
                DepthBiasClamp = 0.0f,
                FillMode = FillMode.Solid,
                IsAntialiasedLineEnabled = true,
                IsDepthClipEnabled = true,
                IsFrontCounterClockwise = true,
                IsMultisampleEnabled = true,
                IsScissorEnabled = false,
                SlopeScaledDepthBias = 0.0f
            };
            rsSolid = new RasterizerState(device, rsd);
            rsd.FillMode = FillMode.Wireframe;
            rsWireframe = new RasterizerState(device, rsd);
            rsd.CullMode = CullMode.None;
            rsWireframeDblSided = new RasterizerState(device, rsd);
            rsd.FillMode = FillMode.Solid;
            rsSolidDblSided = new RasterizerState(device, rsd);


            BlendStateDescription bsd = new BlendStateDescription()
            {
                AlphaToCoverageEnable = false,//true,
                IndependentBlendEnable = false,
            };
            bsd.RenderTarget[0].AlphaBlendOperation = BlendOperation.Add;
            bsd.RenderTarget[0].BlendOperation = BlendOperation.Add;
            bsd.RenderTarget[0].DestinationAlphaBlend = BlendOption.One;
            bsd.RenderTarget[0].DestinationBlend = BlendOption.InverseSourceAlpha;
            bsd.RenderTarget[0].IsBlendEnabled = true;
            bsd.RenderTarget[0].RenderTargetWriteMask = ColorWriteMaskFlags.All;
            bsd.RenderTarget[0].SourceAlphaBlend = BlendOption.Zero;
            bsd.RenderTarget[0].SourceBlend = BlendOption.SourceAlpha;
            bsd.RenderTarget[1] = bsd.RenderTarget[0];
            bsd.RenderTarget[2] = bsd.RenderTarget[0];
            bsd.RenderTarget[3] = bsd.RenderTarget[0];
            bsDefault = new BlendState(device, bsd);

            bsd.AlphaToCoverageEnable = true;
            bsAlpha = new BlendState(device, bsd);
            // Coverage selects samples; G-buffer values must not blend with the
            // surface behind the grass while writing the grass depth.
            bsd.RenderTarget[0].IsBlendEnabled = false;
            bsGrassCoverage = new BlendState(device, bsd);
            bsd.RenderTarget[0].IsBlendEnabled = true;

            bsd.AlphaToCoverageEnable = false;
            bsd.RenderTarget[0].DestinationBlend = BlendOption.One;
            bsAdd = new BlendState(device, bsd);

            //composite/premultiplied alpha: dest*(1-srcAlpha) + src  (rage grcbsCompositeAlpha)
            bsd.RenderTarget[0].SourceBlend = BlendOption.One;
            bsd.RenderTarget[0].DestinationBlend = BlendOption.InverseSourceAlpha;
            bsParticleComposite = new BlendState(device, bsd);

            //screen blend: src*(1-dst) + dst = 1-(1-src)(1-dst). Asymptotes to white instead of accumulating past
            //it like pure additive, so dense fire/glow doesn't saturate to a hard white disc. With the colour
            //premultiplied by alpha on the CPU this stays alpha-weighted, approximating the game's HDR-tonemapped
            //additive look without an HDR/bloom pass.
            bsd.RenderTarget[0].SourceBlend = BlendOption.InverseDestinationColor;
            bsd.RenderTarget[0].DestinationBlend = BlendOption.One;
            bsParticleScreen = new BlendState(device, bsd);

            DepthStencilStateDescription dsd = new DepthStencilStateDescription()
            {
                BackFace = new DepthStencilOperationDescription()
                {
                    Comparison = Comparison.GreaterEqual,
                    DepthFailOperation = StencilOperation.Zero,
                    FailOperation = StencilOperation.Zero,
                    PassOperation = StencilOperation.Zero,
                },
                DepthComparison = Comparison.GreaterEqual,
                DepthWriteMask = DepthWriteMask.All,
                FrontFace = new DepthStencilOperationDescription()
                {
                    Comparison = Comparison.GreaterEqual,
                    DepthFailOperation = StencilOperation.Zero,
                    FailOperation = StencilOperation.Zero,
                    PassOperation = StencilOperation.Zero
                },
                IsDepthEnabled = true,
                IsStencilEnabled = false,
                StencilReadMask = 0,
                StencilWriteMask = 0
            };
            dsEnabled = new DepthStencilState(device, dsd);
            var waterBlend = new BlendStateDescription();
            waterBlend.RenderTarget[0].RenderTargetWriteMask = 0;
            bsWaterDepth = new BlendState(device, waterBlend);
            var waterDepth = dsd;
            waterDepth.DepthComparison = Comparison.Equal;
            waterDepth.DepthWriteMask = DepthWriteMask.Zero;
            waterDepth.IsStencilEnabled = true;
            waterDepth.StencilReadMask = 1;
            waterDepth.StencilWriteMask = 1;
            waterDepth.FrontFace = waterDepth.BackFace = new DepthStencilOperationDescription
            {
                Comparison = Comparison.NotEqual, PassOperation = StencilOperation.Replace,
                FailOperation = StencilOperation.Keep, DepthFailOperation = StencilOperation.Keep
            };
            dsWaterColour = new DepthStencilState(device, waterDepth);
            var hairDepth = dsd;
            hairDepth.IsStencilEnabled = true;
            hairDepth.StencilReadMask = 1;
            hairDepth.StencilWriteMask = 1;
            hairDepth.FrontFace = hairDepth.BackFace = new DepthStencilOperationDescription
            {
                Comparison = Comparison.Always, PassOperation = StencilOperation.Replace,
                FailOperation = StencilOperation.Keep, DepthFailOperation = StencilOperation.Keep
            };
            dsHairMark = new DepthStencilState(device, hairDepth);
            hairDepth.DepthWriteMask = DepthWriteMask.Zero;
            hairDepth.FrontFace = hairDepth.BackFace = new DepthStencilOperationDescription
            {
                Comparison = Comparison.Equal, PassOperation = StencilOperation.Zero,
                FailOperation = StencilOperation.Keep, DepthFailOperation = StencilOperation.Keep
            };
            dsHairNormals = new DepthStencilState(device, hairDepth);
            var hairBlend = new BlendStateDescription { IndependentBlendEnable = true };
            hairBlend.RenderTarget[1].RenderTargetWriteMask = ColorWriteMaskFlags.Red | ColorWriteMaskFlags.Green | ColorWriteMaskFlags.Blue;
            hairBlend.RenderTarget[3].RenderTargetWriteMask = ColorWriteMaskFlags.Red | ColorWriteMaskFlags.Green;
            bsHairNormals = new BlendState(device, hairBlend);
            dsd.DepthWriteMask = DepthWriteMask.Zero;
            dsDisableWrite = new DepthStencilState(device, dsd);
            dsd.DepthComparison = Comparison.LessEqual;
            dsDisableWriteRev = new DepthStencilState(device, dsd);
            dsd.DepthComparison = Comparison.Always;
            dsDisableComp = new DepthStencilState(device, dsd);
            dsd.IsDepthEnabled = false;
            dsDisableAll = new DepthStencilState(device, dsd);
        }



        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            upscaler?.Dispose();
            upscaler = null;
            mipBiasSamplers.Dispose();
            entityAmbient.Dispose();

            dsEnabled.Dispose();
            bsWaterDepth.Dispose();
            dsWaterColour.Dispose();
            dsDisableWriteRev.Dispose();
            dsDisableWrite.Dispose();
            dsDisableComp.Dispose();
            dsDisableAll.Dispose();
            bsDefault.Dispose();
            bsAlpha.Dispose();
            bsGrassCoverage.Dispose();
            bsHairNormals.Dispose();
            dsHairMark.Dispose();
            dsHairNormals.Dispose();
            bsAdd.Dispose();
            bsParticleComposite.Dispose();
            bsParticleScreen.Dispose();
            rsSolid.Dispose();
            rsWireframe.Dispose();
            rsSolidDblSided.Dispose();
            rsWireframeDblSided.Dispose();

            DisposeGpuScene();

            Outline.Dispose();
            Widgets.Dispose();
            Paths.Dispose();
            Particles.Dispose();
            DistLights.Dispose();
            Shadow.Dispose();
            Bounds.Dispose();
            Marker.Dispose();
            Terrain.Dispose();
            GrassFur.Dispose();
            Trees.Dispose();
            TreesLod.Dispose();
            Skydome.Dispose();
            Clouds.Dispose();
            Basic.Dispose();
            Cable.Dispose();
            Water.Dispose();


            if (DefScene != null)
            {
                DefScene.Dispose();
                DefScene = null;
            }

            if (HDR != null)
            {
                HDR.Dispose();
                HDR = null;
            }

            if (Shadowmap != null)
            {
                Shadowmap.Dispose();
                Shadowmap = null;
            }
        }


        public void SetGlobalLightParams(ShaderGlobalLights lights)
        {
            GlobalLights.CurrentSunDir = lights.CurrentSunDir;
            GlobalLights.CurrentMoonDir = lights.CurrentMoonDir;
            GlobalLights.HdrEnabled = lights.HdrEnabled;
            GlobalLights.HdrIntensity = lights.HdrIntensity;
            GlobalLights.SpecularEnabled = lights.SpecularEnabled;
            GlobalLights.Weather = lights.Weather;
            GlobalLights.Params = lights.Params;
            GlobalLights.InteriorAmbientUp = lights.InteriorAmbientUp;
            GlobalLights.InteriorAmbientDown = lights.InteriorAmbientDown;
        }

        private void ApplyUpscaleMode()
        {
            var mode = UpscaleMode;
            if ((upscaler != null) && (mode.GetUpscaler() != upscaler.Mode.GetUpscaler()))
            {
                upscaler.Dispose();
                upscaler = null;
            }
            if (mode == UpscaleMode.Off)
            {
                return;
            }
            if (upscaler == null)
            {
                upscaler = SceneUpscaler.Create(Device, mode);
                if (upscaler == null)
                {
                    UpscaleMode = UpscaleMode.Off;
                    UpscalerFailed?.Invoke(mode.GetUpscaler(), false);
                }
            }
            else if (mode != upscaler.Mode)
            {
                upscaler.SetMode(mode);
            }
            if (upscalerReset)
            {
                upscalerReset = false;
                upscaler?.Reset();
            }
        }

        /// <summary>Tells the upscaler that the next frame has nothing to do with the last.</summary>
        public void ResetUpscaler()
        {
            upscalerReset = true;
        }

        /// <summary>The camera for rendering the scene itself. Overlays drawn after UpscaleScene should use the original.</summary>
        public Camera GetSceneCamera(Camera camera)
        {
            return (Upscaling && (upscaler != null)) ? upscaler.GetSceneCamera(camera) : camera;
        }

        private void UpdateUpscaler(DeviceContext context)
        {
            Upscaling = false;
            ApplyUpscaleMode();
            if (deferred && hdr && (upscaler != null) && (DXMan.backbuffer != null)) //its input is the deferred HDR scene
            {
                var size = DXMan.backbuffer.Description;
                Upscaling = upscaler.BeginFrame(context, size.Width, size.Height);
            }
            DefScene?.SetRenderSize(DXMan, Upscaling ? upscaler?.RenderSize : null);

            mipBiasSamplers.SetBias(Upscaling ? (upscaler?.MipBias ?? 0.0f) : 0.0f);
        }

        /// <summary>Upscales the scene, and leaves the result bound for overlays. Does nothing when not upscaling.</summary>
        public void UpscaleScene(DeviceContext context, Camera camera)
        {
            if (!Upscaling || (upscaler == null) || (DefScene?.SceneColour == null))
            {
                return;
            }

            context.Rasterizer.State = rsSolid;
            if (!upscaler.Upscale(context, DefScene.SceneColour, CurrentElapsedTime))
            {
                UpscaleMode = UpscaleMode.Off; //selecting it again starts it anew
                UpscalerFailed?.Invoke(upscaler.Mode.GetUpscaler(), true);
            }

            Camera = camera;
            RenderSceneOverlays(context);
            context.OutputMerger.BlendState = bsDefault;
        }

        public void BeginFrame(DeviceContext context, double currentRealTime, float elapsedTime)
        {
            if (disposed) return;

            CurrentRealTime = currentRealTime;
            CurrentElapsedTime = elapsedTime;

            shadowcasters.Clear();
            if (shadows && (Shadowmap == null))
            {
                Shadowmap = new Shadowmap(Device);
            }
            if (!shadows && (Shadowmap != null))
            {
                Shadowmap.Dispose();
                Shadowmap = null;
            }
            BeginGpuScene();
            if (hdr && (HDR == null))
            {
                HDR = new PostProcessor(DXMan);
                HDR.OnWindowResize(DXMan);
                HDR.LumBlendSpeed = hdrLumBlendSpeed;
            }
            if (!hdr && (HDR != null))
            {
                HDR.Dispose();
                HDR = null;
            }
            if (deferred && (DefScene == null))
            {
                DefScene = new DeferredScene(DXMan);
                DefScene.OnWindowResize(DXMan);
            }
            if (!deferred && (DefScene != null))
            {
                DefScene.Dispose();
                DefScene = null;
            }
            UpdateUpscaler(context);


            foreach (var bucket in RenderBuckets)
            {
                bucket.Clear();
            }
            WorldKey = GpuWorld.KeyBefore;
            keepsKeys = false;

            RenderBoundGeoms.Clear();
            RenderInstBatches.Clear();
            RenderLights.Clear();
            RenderLODLights.Clear();
            RenderDistLODLights.Clear();
            RenderPathBatches.Clear();
            RenderWaterQuads.Clear();


            if (DefScene != null)
            {
                DefScene.Clear(context);
                DefScene.ClearDepth(context);
            }
            if (HDR != null)
            {
                if (HdrClearColour.HasValue) HDR.ClearColour = HdrClearColour.Value;
                HDR.EnableBloom = hdrBloom;
                HDR.FixedAvgLuminance = HdrFixedLuminance;
                HDR.Clear(context);
                HDR.ClearDepth(context);
            }

            if (DefScene != null)
            {
                DefScene.SetSceneColour(context);
            }
            else if (HDR != null)
            {
                HDR.SetPrimary(context); //for rendering some things before shadowmaps... (eg sky)
            }
            else
            {
                DXMan.SetDefaultRenderTarget(context, encodeLinearColour: true);
            }

            Skydome.EnableHDR = hdr;
            Clouds.EnableHDR = hdr;

            Basic.Deferred = deferred;
            Cable.Deferred = deferred;
            Water.Deferred = deferred;
            Terrain.Deferred = deferred;
            Trees.Deferred = deferred;
            TreesLod.Deferred = deferred;
            GrassFur.Deferred = deferred;
        }


        public void EnsureShaderTextures(GameFileCache gameFileCache, RenderableCache renderableCache)
        {
            if (!gameFileCache.IsInited) return;

            GameFileCache = gameFileCache;
            RenderableCache = renderableCache;

            uint graphics = 3154743001; //JenkHash.GenHash("graphics");
            uint waterbump = 2826194296; //JenkHash.GenHash("waterbump");
            uint waterbump2 = 209023451; //JenkHash.GenHash("waterbump2");
            uint waterfog = 4047019542;
            Water.waterbump = EnsureTexture(graphics, waterbump);
            Water.waterbump2 = EnsureTexture(graphics, waterbump2);
            Water.waterfog = EnsureTexture(graphics, waterfog);



        }

        private RenderableTexture? EnsureTexture(uint texDict, uint texName)
        {
            var ytd = GameFileCache?.GetYtd(texDict);
            if ((ytd != null) && (ytd.Loaded) && (ytd.TextureDict != null))
            {
                var dtex = ytd.TextureDict.Lookup(texName);
                return dtex != null ? RenderableCache.GetRenderableTexture(dtex) : null;
            }
            return null;
        }

        public void RenderQueued(DeviceContext context, Camera viewCamera, Vector4 wind, float timeOfDay)
        {
            GeometryCount = 0;
            var camera = GetSceneCamera(viewCamera);
            Camera = camera;


            SetShaderRenderModeParams();

            Basic.WindVector = wind;
            Shadow.WindVector = wind;
            Trees.WindVector = wind;
            Trees.WindTimer = (float)CurrentRealTime;
            TreesLod.WindVector = wind;
            TreesLod.WindTimer = (float)CurrentRealTime;
            Water.CurrentRealTime = CurrentRealTime;
            Water.CurrentElapsedTime = CurrentElapsedTime;

            passesBegun = false;
            PrepareGpuScene();
            ChooseWorld(context);
            CullDetails(context, timeOfDay);
            GroupBatches();

            FrameBenchmark.Lap(FramePhase.GroupBatches);
            FrameBenchmark.GpuLap(context, GpuPhase.SkyAndClear);

            if (shadows && (Shadowmap != null))
            {
                RenderShadowmap(context, viewCamera);
            }
            BuildDrawCommands(context, viewCamera);
            passesBegun = true;
            FrameBenchmark.ShadowDraws = GeometryCount;
            FrameBenchmark.Lap(FramePhase.Shadow);
            FrameBenchmark.GpuLap(context, GpuPhase.Shadow);


            SetSceneTargets(context);

            for (int i = 0; i < RenderBuckets.Count; i++) //"solid" objects pass
            {
                var bucket = RenderBuckets[i];

                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.DepthStencilState = dsEnabled;
                context.Rasterizer.State = wireframe ? rsWireframe : rsSolid;

                if (bucket.TerrainBatches.Count > 0)
                {
                    RenderGeometryBatches(context, bucket.TerrainBatches, Terrain);
                }
                if (bucket.BasicBatches.Count > 0)
                {
                    RenderGeometryBatches(context, bucket.BasicBatches, Basic);
                }
                if (bucket.TreesBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                    RenderGeometryBatches(context, bucket.TreesBatches, Trees);
                }
                if (bucket.TreesLodBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                    RenderGeometryBatches(context, bucket.TreesLodBatches, TreesLod);
                }
                if (bucket.CutoutBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                    RenderGeometryBatches(context, bucket.CutoutBatches, Basic);
                }
                if (bucket.GrassFurBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                    context.OutputMerger.BlendState = bsAlpha;
                    RenderGrassFurBatches(context, bucket.GrassFurBatches);
                    context.OutputMerger.BlendState = bsDefault;
                }
                if (bucket.ClothBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                    RenderGeometryBatches(context, bucket.ClothBatches, Basic);
                }
                if (bucket.CableBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframe : rsSolid;
                    RenderGeometryBatches(context, bucket.CableBatches, Cable);
                }
                if (bucket.DecalBatches.Count > 0)
                {
                    context.Rasterizer.State = wireframe ? rsWireframe : rsSolid;
                    context.OutputMerger.DepthStencilState = dsDisableWrite;
                    Basic.DecalMode = true;
                    RenderGeometryBatches(context, bucket.DecalBatches, Basic);
                    Basic.DecalMode = false;
                    context.OutputMerger.DepthStencilState = dsEnabled;
                }
            }


            FrameBenchmark.Lap(FramePhase.Solid);
            FrameBenchmark.GpuLap(context, GpuPhase.Solid);

            RenderHair(context);

            if (RenderInstBatches.Count > 0) //grass pass
            {
                context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
                context.OutputMerger.BlendState = bsGrassCoverage;
                Basic.DecalMode = false;
                Basic.AlphaScale = 1.0f;
                Basic.SetShader(context);
                Basic.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
                SetEntityAmbient(context, Vector2.One);
                for (int i = 0; i < RenderInstBatches.Count; i++)
                {
                    RenderInstancedBatch(context, i);
                }
                context.VertexShader.SetShaderResource(3, null);
                Basic.UnbindResources(context);
                Basic.AlphaScale = 1.0f;
                Basic.DecalMode = false;
                context.OutputMerger.BlendState = bsDefault;
            }




            context.OutputMerger.BlendState = bsDefault;
            context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
            context.OutputMerger.DepthStencilState = dsEnabled;
            if (RenderWaterQuads.Count > 0) //render water quads
            {
                Water.SetShader(context);
                Water.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
                // Resolve the nearest surface before blending. Overlapping XML quads
                // must contribute colour only once, including at identical heights.
                context.OutputMerger.GetRenderTargets(out DepthStencilView waterDepth);
                using (waterDepth)
                    context.ClearDepthStencilView(waterDepth, DepthStencilClearFlags.Stencil, 0, 0);
                context.OutputMerger.BlendState = bsWaterDepth;
                for (int i = 0; i < RenderWaterQuads.Count; i++)
                {
                    Water.RenderWaterQuad(context, RenderWaterQuads[i]);
                }
                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.SetDepthStencilState(dsWaterColour, 1);
                for (int i = 0; i < RenderWaterQuads.Count; i++)
                {
                    Water.RenderWaterQuad(context, RenderWaterQuads[i]);
                }
                Water.UnbindResources(context);
                context.OutputMerger.DepthStencilState = dsEnabled;
            }
            for (int i = 0; i < RenderBuckets.Count; i++) //main water geoms pass
            {
                var bucket = RenderBuckets[i];
                if (bucket.WaterBatches.Count > 0)
                {
                    RenderGeometryBatches(context, bucket.WaterBatches, Water);
                }
            }

            context.OutputMerger.DepthStencilState = dsDisableWrite;
            for (int i = 0; i < RenderBuckets.Count; i++) //water decals pass
            {
                var bucket = RenderBuckets[i];
                if (bucket.Water2Batches.Count > 0)
                {
                    RenderGeometryBatches(context, bucket.Water2Batches, Water);
                }
            }



            //TODO: needs second gbuffer pass?
            Basic.DecalMode = true;
            for (int i = 0; i < RenderBuckets.Count; i++) //alphablended and glass pass
            {
                var bucket = RenderBuckets[i];

                if (bucket.AlphaBatches.Count > 0)
                {
                    //context.OutputMerger.BlendState = bsAlpha;
                    RenderGeometryBatches(context, bucket.AlphaBatches, Basic);
                }
                if (bucket.GlassBatches.Count > 0)
                {
                    RenderGeometryBatches(context, bucket.GlassBatches, Basic);
                }
            }
            Basic.DecalMode = false;
            context.OutputMerger.DepthStencilState = dsEnabled;

            FrameBenchmark.Lap(FramePhase.Forward);
            FrameBenchmark.GpuLap(context, GpuPhase.Forward);



            if (DefScene != null)
            {
                context.Rasterizer.State = rsSolid;

                DefScene.SetSceneColour(context);

                DefScene.RenderLights(context, camera, Shadowmap, GlobalLights);

                if (RenderLODLights.Count > 0) //LOD lights pass
                {
                    context.OutputMerger.BlendState = bsAdd; //additive blend for lights...
                    context.OutputMerger.DepthStencilState = dsDisableWriteRev;//only render parts behind or at surface
                    DefScene.RenderLights(context, camera, RenderLODLights, timeOfDay, GpuScene?.Culler, StopGpuDriven);
                }

                if (RenderLights.Count > 0)
                {
                    context.OutputMerger.BlendState = bsAdd; //additive blend for lights...
                    context.OutputMerger.DepthStencilState = dsDisableWriteRev;//only render parts behind or at surface
                    DefScene.RenderLights(context, camera, RenderLights, timeOfDay);
                }
            }

            Basic.Deferred = false;

            FrameBenchmark.Lap(FramePhase.Lights);
            FrameBenchmark.GpuLap(context, GpuPhase.Lights);



            if (RenderDistLODLights.Count > 0) //distant LOD lights pass
            {
                context.Rasterizer.State = rsSolidDblSided;
                context.OutputMerger.BlendState = bsAdd; //additive blend for distant lod lights...
                context.OutputMerger.DepthStencilState = dsDisableWrite;
                DistLights.SetShader(context);
                DistLights.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
                for (int i = 0; i < RenderDistLODLights.Count; i++)
                {
                    DistLights.RenderBatch(context, RenderDistLODLights[i]);
                }
                DistLights.UnbindResources(context);
                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.DepthStencilState = dsEnabled;
            }



            RenderAlphaMaterials(context);

            if (renderfog && HDR != null)
            {
                context.Rasterizer.State = rsSolid;
                context.OutputMerger.DepthStencilState = dsDisableAll;
                HDR.RenderAtmosphere(context, DefScene, Camera, GlobalLights);
                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.DepthStencilState = dsEnabled;
            }

            if (!Upscaling)
            {
                RenderSceneOverlays(context);
            }


            context.OutputMerger.BlendState = bsDefault;


            FrameBenchmark.Lap(FramePhase.Atmosphere);
            FrameBenchmark.GpuLap(context, GpuPhase.Atmosphere);

            RenderedGeometries = GeometryCount;

        }

        private void RenderSceneOverlays(DeviceContext context)
        {
            if (RenderBoundGeoms.Count > 0) //collision meshes pass
            {
                if (Upscaling)
                {
                    upscaler?.Output?.ClearDepth(context);
                }
                else if (DefScene != null)
                {
                    DefScene.ClearDepth(context);
                }
                else
                {
                    ClearDepth(context); //draw over everything else
                }

                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.DepthStencilState = dsEnabled;
                context.Rasterizer.State = wireframe ? rsWireframe : rsSolid;

                RenderBoundGeometryBatch(context, RenderBoundGeoms);
            }


            if (RenderPathBatches.Count > 0) //paths pass
            {
                //ClearDepth(context); //draw over everything else

                context.OutputMerger.BlendState = bsDefault;
                context.OutputMerger.DepthStencilState = PathsDepthClip ? dsDisableWrite : dsDisableAll;// dsEnabled; //
                context.Rasterizer.State = rsSolid;

                Paths.RenderBatches(context, RenderPathBatches, Camera, GlobalLights, SelectedScenarioNodePosition);
            }
        }

        public void RenderFinalPass(DeviceContext context)
        {
            context.Rasterizer.State = rsSolid;
            context.OutputMerger.BlendState = bsDefault;
            context.OutputMerger.DepthStencilState = dsDisableAll;

            if (HDR != null)
            {
                if (DefScene != null && DefScene.SSAASampleCount > 1 && !Upscaling)
                {
                    HDR.SetPrimary(context);
                    DefScene.SSAAPass(context);
                }

                HDR.ReferenceWeather = GlobalLights.Weather;
                HDR.Render(DXMan, CurrentElapsedTime, DefScene, Upscaling ? upscaler?.Output : null);
            }
            else if (DefScene != null)
            {
                DXMan.SetDefaultRenderTarget(context, encodeLinearColour: true);
                DefScene.SSAAPass(context);
            }

            // Screen overlays supply display colours rather than scene lighting.
            DXMan.SetDefaultRenderTarget(context);
            Basic.Deferred = deferred;
        }

        /// <summary>Sorts what was enqueued by the pass that draws it.</summary>
        internal void GroupBatches()
        {
            shadowbatches.Clear();
            for (int i = 0; i < RenderBuckets.Count; i++)
            {
                var bucket = RenderBuckets[i];

                //sort the bucket's batches based on the shader file hashes
                bucket.GroupBatches();

                if (shadows)
                {
                    foreach (var family in ShaderRenderBucket.ShadowFamilies)
                    {
                        foreach (var batch in bucket.GetBatches(family)!)
                        {
                            if (ShaderRenderBucket.CastsShadow(batch.Key.ShaderFile.Hash, (byte)bucket.Index))
                            {
                                shadowbatches.Add(batch);
                            }
                        }
                    }
                }
            }
        }

        internal void BeginGpuScene()
        {
            if (!GpuDriven)
            {
                DisposeGpuScene();
                return;
            }
            try
            {
                GpuScene ??= new GpuScene(Device, this);
                GpuScene.BeginFrame();
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
        }

        /// <summary>
        /// Adds an entity to what the GPU draws. The result goes into the <see cref="RenderableInst"/> that its geometries are
        /// enqueued with. Whatever of it the GPU cannot draw is still drawn on the old path.
        /// </summary>
        /// <param name="inView">The CPU has found the entity in the view of the camera.</param>
        internal GpuInstance? Submit(YmapEntityDef entity, in RenderableInst inst, bool inView)
        {
            if (keepsKeys)
            {
                return null; //the GPU has its own list of the world, and draws nothing else then
            }
            try
            {
                return GpuScene?.Submit(entity, inst, inView);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
                return null;
            }
        }

        /// <summary>Brings the scene up to date with what was enqueued. What it cannot draw any more goes back to the old path.</summary>
        internal void PrepareGpuScene()
        {
            Basic.SpecularEnable = GlobalLights.SpecularEnabled;
            try
            {
                GpuScene?.Prepare();
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
        }

        /// <summary>
        /// From now on the CPU only enqueues what the GPU cannot draw of the world, and says with <see cref="WorldKey"/>
        /// where that belongs.
        /// </summary>
        internal void BeginPicking(GpuWorld world)
        {
            world.IsPicking = true;
            keepsKeys = true;
            foreach (var bucket in RenderBuckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    batch.TakeBack(GpuScene!);
                    batch.Keys.Clear();
                    for (int i = 0; i < batch.Geometries.Count; i++)
                    {
                        batch.Keys.Add(GpuWorld.KeyBefore);
                    }
                }
            }
        }

        /// <summary>Binds what the world is drawn to.</summary>
        private void SetSceneTargets(DeviceContext context)
        {
            if (DefScene != null)
            {
                DefScene.SetGBuffers(context);
            }
            else if (HDR != null)
            {
                HDR.SetPrimary(context);
            }
            else
            {
                DXMan.SetDefaultRenderTarget(context, encodeLinearColour: true);
            }
        }

        /// <summary>For the depth of what other things may be hidden behind, drawn as in the pass for solid objects.</summary>
        internal void SetOccluderTarget(DeviceContext context, DepthStencilView depth)
        {
            context.OutputMerger.SetRenderTargets(depth, (RenderTargetView?)null);
            context.OutputMerger.BlendState = bsDefault;
            context.OutputMerger.DepthStencilState = dsEnabled;
            context.Rasterizer.State = rsSolid;
        }

        /// <summary>What of the view decides which meshes are hidden, or null if all are drawn.</summary>
        private OcclusionView? GetOcclusionView()
        {
            if (wireframe || (RenderMode != WorldRenderMode.Default))
            {
                return null; //something may be seen through what is in front of it
            }
            var terrain = false; //that the CPU draws first, and of which nobody knows whether it is solid
            foreach (var batch in EnsureRenderBucket(0).Batches.Values)
            {
                terrain |= (batch.Count > 0) && (ShaderRenderBucket.GetFamily(batch.Key.ShaderFile.Hash, 0) == ShaderFamily.Terrain);
            }
            return new OcclusionView(Camera, Basic.WindVector, terrain);
        }

        private void ChooseWorld(DeviceContext context)
        {
            if (GpuScene?.World is not { IsPicking: true } world)
            {
                return;
            }
            try
            {
                var division = world.Division;
                GpuScene.UpdateReported();
                if ((world.Division == division) && world.BuildLists(RenderBuckets))
                {
                    SetSceneTargets(context); //tells how large the picture is
                    world.Choose(context, GetOcclusionView());
                    GeometryCount += world.DrawnMeshes;
                }
                else
                {
                    PickAgain(); //what the CPU has enqueued does not go with what the GPU would draw
                }
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
        }

        /// <summary>Lets the GPU find out which grass and LOD lights can be seen. All are drawn if it does not.</summary>
        private void CullDetails(DeviceContext context, float timeOfDay)
        {
            if ((GpuScene == null) || wireframe)
            {
                return;
            }
            try
            {
                GpuScene.Culler.Cull(context, Camera, GpuScene.World, Basic.WindVector, timeOfDay, RenderInstBatches, RenderLODLights, (DefScene != null) ? DefScene.GetIndexCount : null);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
        }

        /// <summary>Puts all that the GPU would have picked into the batches.</summary>
        private void PickAgain()
        {
            GpuScene!.World!.IsPicking = false;
            foreach (var bucket in RenderBuckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    batch.RemoveWorld();
                }
            }
            PickOnCpu?.Invoke();
            foreach (var bucket in RenderBuckets)
            {
                foreach (var batch in bucket.Batches.Values)
                {
                    batch.AddLater();
                }
            }
        }

        private void BuildDrawCommands(DeviceContext context, Camera viewCamera)
        {
            try
            {
                GpuScene?.BuildCommands(context, RenderBuckets, viewCamera.ViewFrustum);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
        }

        internal void DisposeGpuScene()
        {
            GpuScene?.Dispose();
            GpuScene = null;
        }

        internal void StopGpuDriven(Exception ex)
        {
            Device.ThrowIfLost();
            if (GpuScene != null)
            {
                GpuScene.EndPass(Device.ImmediateContext);
                if (GpuScene.World is { IsPicking: true })
                {
                    PickAgain();
                    if (!passesBegun)
                    {
                        GroupBatches();
                    }
                }
                foreach (var bucket in RenderBuckets)
                {
                    foreach (var batch in bucket.Batches.Values)
                    {
                        batch.TakeBack(GpuScene);
                    }
                }
            }
            DisposeGpuScene();
            GpuDriven = false;
            GpuDrivenFailed?.Invoke(ex.Message);
        }

        /// <summary>
        /// Finds the casters that are not drawn by the GPU scene, or all if there is none. If the GPU picks, it only draws the
        /// world, and not what was submitted before that, such as the props of a cutscene.
        /// </summary>
        private void FindShadowCasters(float maxdist)
        {
            shadowcasters.Clear();
            var submitted = GpuScene is { World: not { IsPicking: true } };
            foreach (var batch in shadowbatches)
            {
                foreach (ref var geometry in CollectionsMarshal.AsSpan(batch.Geometries))
                {
                    if (submitted && (geometry.Inst.GpuInstance != null) && geometry.Geom.OnGpu)
                    {
                        continue;
                    }
                    if (geometry.Inst.CastShadow && (!geometry.Geom.isHair || PedMaterial.CastsHairShadow(geometry.Geom.HairOrder, hairShadowProxies.Contains(geometry.Inst.Renderable))))
                    {
                        float idist = geometry.Inst.Distance - geometry.Inst.Radius;
                        if (idist <= maxdist)
                        {
                            shadowcasters.Add(geometry);
                        }
                    }
                }
            }
        }

        /// <summary>Whether something casts a shadow into a cascade. GpuShadowCullCS does the same.</summary>
        internal static bool IsInCascade(in RenderableInst inst, ShadowmapCascade cascade, Vector3 sceneOrigin)
        {
            float minrad = cascade.WorldUnitsPerTexel * 5.0f;
            if (inst.Radius <= minrad)
            {
                return false; //don't render little things
            }
            Vector3 iscenepos = inst.Position - sceneOrigin;
            Vector3 ilightpos = cascade.Matrix.Multiply(iscenepos + inst.BSCenter);
            float worldtocascade = cascade.WorldUnitsToCascadeUnits * 2.0f;
            float ilightradf = inst.Radius * worldtocascade;
            float ilightminx = ilightpos.X - ilightradf;
            float ilightmaxx = ilightpos.X + ilightradf;
            float ilightminy = ilightpos.Y - ilightradf;
            float ilightmaxy = ilightpos.Y + ilightradf;
            return (ilightmaxx > -1.0f) && (ilightminx < 1.0f) && (ilightmaxy > -1.0f) && (ilightminy < 1.0f);
        }

        internal void RenderShadowmap(DeviceContext context, Camera camera)
        {
            if (Shadowmap == null) return;
            context.OutputMerger.BlendState = bsDefault;
            context.OutputMerger.DepthStencilState = dsEnabled;
            context.Rasterizer.State = rsSolid;

            float maxdist = Shadowmap.maxShadowDistance;// 3000.0f;// cascade.IntervalFar * 5.0f;

            //find the casters within range
            shadowcastercount = 0;
            hairShadowProxies.Clear();
            foreach (var batch in shadowbatches)
            {
                foreach (ref var geometry in CollectionsMarshal.AsSpan(batch.Geometries))
                {
                    if (geometry.Geom.isHair && geometry.Geom.HairOrder == 8)
                    {
                        hairShadowProxies.Add(geometry.Inst.Renderable);
                    }
                }
            }

            try
            {
                GpuScene?.PickCasters(maxdist);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
            }
            FindShadowCasters(maxdist);

            //render cascades
            Shadowmap.BeginUpdate(context, camera, GlobalLights.Params.LightDir, shadowcasters, GpuScene?.CasterMin, GpuScene?.CasterMax);
            if (GpuScene != null)
            {
                try
                {
                    GpuScene.DrawShadows(context, Shadowmap, Shadow.WindVector);
                    GeometryCount += GpuScene.DrawnMeshes;
                }
                catch (Exception ex) when (ex is not DeviceLostException)
                {
                    var picking = GpuScene.World is { IsPicking: true };
                    StopGpuDriven(ex);
                    FindShadowCasters(maxdist);
                    if (picking) //otherwise the cascades fit all casters already
                    {
                        Shadowmap.EndUpdate(context);
                        Shadowmap.BeginUpdate(context, camera, GlobalLights.Params.LightDir, shadowcasters);
                    }
                }
            }
            for (int i = 0; i < Shadowmap.CascadeCount; i++)
            {
                var cascade = Shadowmap.Cascades[i];

                Shadowmap.BeginDepthRender(context, i);

                shadowbatch.Clear();
                for (int c = 0; c < shadowcasters.Count; c++)
                {
                    //if the caster overlaps the cascade, draw it
                    var caster = shadowcasters[c];
                    if (IsInCascade(caster.Inst, cascade, Shadowmap.SceneOrigin))
                    {
                        shadowcastercount++;
                        caster.Inst.CamRel = caster.Inst.Position - Shadowmap.SceneOrigin;
                        shadowbatch.Add(caster);
                    }
                }

                Shadow.SetShader(context);
                Shadow.SetSceneVars(context, cascade.Matrix, Shadowmap.GetSceneVarsAddress(i));
                RenderGeometryBatch(context, shadowbatch, Shadow);

            }
            Shadowmap.EndUpdate(context);
            Shadow.ResetSceneVars(context);
            Shadow.UnbindResources(context);

            context.OutputMerger.BlendState = bsDefault;
            context.OutputMerger.DepthStencilState = dsEnabled;
            context.Rasterizer.State = rsSolid;
        }


        private readonly List<RenderableGeometryInst> hairGeometry = new();
        private readonly HashSet<(Renderable, Vector3, Quaternion, Vector3)> renderedHairInstances = new();
        private readonly HashSet<Renderable> hairShadowProxies = new();
        private readonly List<RenderableGeometryInst> hairDraw = new();

        private static bool SameHairInstance(RenderableInst a, RenderableInst b) =>
            a.Renderable == b.Renderable && a.Position == b.Position && a.Orientation == b.Orientation && a.Scale == b.Scale;

        private void RenderHair(DeviceContext context)
        {
            hairGeometry.Clear();
            renderedHairInstances.Clear();
            foreach (var bucket in RenderBuckets)
                foreach (var batch in bucket.HairBatches)
                    hairGeometry.AddRange(batch.Geometries);
            if (hairGeometry.Count == 0) return;
            Basic.SetShader(context);
            Basic.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
            // Ordered hair includes opposite-facing surfaces. Culling is essential:
            // an inward-facing cap must not consume the stencil before its outer face.
            context.Rasterizer.State = wireframe ? rsWireframe : rsSolid;
            var depth = DefScene?.GBuffers?.DSV;
            foreach (var strands in hairGeometry)
            {
                if (strands.Geom.HairOrder > 0) continue;
                var key = (strands.Inst.Renderable, strands.Inst.Position, strands.Inst.Orientation, strands.Inst.Scale);
                if (!renderedHairInstances.Add(key)) continue;
                // Each cap may affect only the surviving strand pixels of this instance.
                // Clear stencil (not depth) so different peds cannot mask one another.
                if (depth != null) context.ClearDepthStencilView(depth, DepthStencilClearFlags.Stencil, 0, 0);
                context.OutputMerger.SetDepthStencilState(depth != null ? dsHairMark : dsEnabled, 1);
                context.OutputMerger.BlendState = bsDefault;
                hairDraw.Clear();
                foreach (var layer in hairGeometry)
                {
                    if (layer.Geom.HairOrder <= 0 && SameHairInstance(layer.Inst, strands.Inst)) hairDraw.Add(layer);
                }
                RenderGeometryBatch(context, hairDraw, Basic);
                if (depth == null) continue; // No normal cap in the forward/special pass.
                hairDraw.Clear();
                foreach (var cap in hairGeometry)
                {
                    if (cap.Geom.HairOrder == 1 && SameHairInstance(cap.Inst, strands.Inst)) hairDraw.Add(cap);
                }
                context.OutputMerger.SetDepthStencilState(dsHairNormals, 1);
                context.OutputMerger.BlendState = bsHairNormals;
                RenderGeometryBatch(context, hairDraw, Basic);
            }
            Basic.UnbindResources(context);
            context.OutputMerger.DepthStencilState = dsEnabled;
            context.OutputMerger.BlendState = bsDefault;
        }

        private readonly List<RenderableGeometryInst> forwardAlpha = new List<RenderableGeometryInst>();

        private void RenderAlphaMaterials(DeviceContext context)
        {
            forwardAlpha.Clear();
            foreach (var bucket in RenderBuckets)
                foreach (var batch in bucket.ForwardAlphaBatches)
                    forwardAlpha.AddRange(batch.Geometries);
            if (forwardAlpha.Count == 0) return;

            // Blend lit fences and cloth over opaque scene colour; never blend its normals
            // or material parameters into an unrelated surface's G-buffer.
            forwardAlpha.Sort((a, b) => b.Inst.Distance.CompareTo(a.Inst.Distance));
            bool wasDeferred = Basic.Deferred;
            Basic.Deferred = false;
            Basic.DecalMode = true;
            context.Rasterizer.State = wireframe ? rsWireframeDblSided : rsSolidDblSided;
            context.OutputMerger.BlendState = bsDefault;
            context.OutputMerger.DepthStencilState = dsDisableWrite;
            Basic.SetShader(context);
            Basic.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
            RenderGeometryBatch(context, forwardAlpha, Basic);
            Basic.UnbindResources(context);
            Basic.DecalMode = false;
            Basic.Deferred = wasDeferred;
            context.OutputMerger.DepthStencilState = dsEnabled;
        }

        private void RenderGeometryBatches(DeviceContext context, List<ShaderBatch> batches, Shader shader)
        {
            var bound = false;
            foreach (var batch in batches)
            {
                // In the order in which it was all enqueued, whoever draws it. What comes last wins where the depth is the same.
                var next = 0;
                for (int i = 0; i < batch.Runs.Count; i++)
                {
                    var run = batch.Runs[i];
                    RenderGeometries(batch, next, run.Before);
                    var picking = GpuScene?.World is { IsPicking: true };
                    if (!TryRenderRun(context, batch, run))
                    {
                        // all of the batch is on the old path now
                        next = picking ? batch.CountUntil(run.After) : run.Before + run.First;
                        break;
                    }
                    next = run.Before;
                }
                RenderGeometries(batch, next, batch.Geometries.Count);
            }
            GpuScene?.EndPass(context);
            if (bound)
            {
                shader.UnbindResources(context);
            }

            void RenderGeometries(ShaderBatch batch, int first, int end)
            {
                if (first >= end)
                {
                    return;
                }
                GpuScene?.EndPass(context);
                if (!bound)
                {
                    shader.SetShader(context);
                    shader.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
                    bound = true;
                }
                RenderGeometryBatch(context, CollectionsMarshal.AsSpan(batch.Geometries)[first..end], shader);
            }
        }

        /// <returns>False if it failed. The scene is gone then, and its draws are back in the batches.</returns>
        private bool TryRenderRun(DeviceContext context, ShaderBatch batch, in DrawRun run)
        {
            try
            {
                GpuScene!.Draw(context, batch, run, Camera, deferred);
                if (GpuScene.World is not { IsPicking: true }) //only the GPU knows how many
                {
                    GeometryCount += run.Count;
                }
                return true;
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
                return false;
            }
        }

        private void RenderGeometryBatch(DeviceContext context, List<RenderableGeometryInst> batch, Shader shader)
        {
            RenderGeometryBatch(context, CollectionsMarshal.AsSpan(batch), shader);
        }
        private void RenderGeometryBatch(DeviceContext context, Span<RenderableGeometryInst> batch, Shader shader)
        {
            GeometryCount += batch.Length;

            RenderableModel? model = null;

            VertexType vtyp = 0;
            bool vtypok = false;
            uint instance = 0;
            Vector2? ambient = null;
            bool useambient = (shader != Shadow); //depth only, nothing reads it
            foreach (ref var geom in batch)
            {
                var gmodel = geom.Geom.Owner;
                if (gmodel == null) continue;
                if ((geom.Inst.InstanceId != instance) || (instance == 0))
                {
                    instance = geom.Inst.InstanceId;
                    shader.SetEntityVars(context, ref geom.Inst);
                    var scale = geom.Inst.AmbientScale ?? Vector2.One;
                    if (useambient && (scale != ambient))
                    {
                        ambient = scale;
                        SetEntityAmbient(context, scale);
                    }
                }

                if (gmodel != model)
                {
                    model = gmodel;
                    shader.SetModelVars(context, model);
                }
                if (geom.Geom.VertexType != vtyp)
                {
                    vtyp = geom.Geom.VertexType;
                    if (!shader.SetInputLayout(context, vtyp))
                    {
                        //vertex type not supported...
                        vtypok = false;
                    }
                    else
                    {
                        vtypok = true;
                    }
                }
                if (vtypok)
                {

                    shader.SetGeomVars(context, geom.Geom);
                    geom.Geom.Render(context);

                }
            }

        }

        private void SetEntityAmbient(DeviceContext context, Vector2 scale)
        {
            entityAmbient.Vars = new Vector4(scale, 0, 0);
            entityAmbient.Update(context);
            entityAmbient.SetPSCBuffer(context, 10);
        }

        private void RenderGrassFurBatches(DeviceContext context, List<ShaderBatch> batches)
        {
            GrassFur.SetShader(context);
            GrassFur.SetSceneVars(context, Camera, Shadowmap, GlobalLights);
            foreach (var batch in batches)
            {
                RenderGrassFurBatch(context, batch.Geometries);
            }
            GrassFur.UnbindResources(context);
        }
        private void RenderGrassFurBatch(DeviceContext context, List<RenderableGeometryInst> batch)
        {
            GeometryCount += batch.Count;

            RenderableModel? model = null;
            VertexType vtyp = 0;
            bool vtypok = false;

            for (int i = 0; i < batch.Count; i++)
            {
                var geom = batch[i];
                var gmodel = geom.Geom.Owner;
                if (gmodel == null) continue;
                GrassFur.SetEntityVars(context, ref geom.Inst);
                SetEntityAmbient(context, geom.Inst.AmbientScale ?? Vector2.One);

                if (gmodel != model)
                {
                    model = gmodel;
                    GrassFur.SetModelVars(context, model);
                }
                if (geom.Geom.VertexType != vtyp)
                {
                    vtyp = geom.Geom.VertexType;
                    vtypok = GrassFur.SetInputLayout(context, vtyp);
                }
                if (vtypok)
                {
                    GrassFur.SetGeomVars(context, geom.Geom);
                    GrassFur.RenderGeom(context, geom.Geom);
                }
            }
        }

        private void RenderBoundGeometryBatch(DeviceContext context, List<RenderableBoundGeometryInst> batch)
        {
            Basic.RenderMode = WorldRenderMode.VertexColour;
            Basic.SetShader(context);
            Basic.SetSceneVars(context, Camera, /*Shadowmap*/ null, GlobalLights);//should this be using shadows??
            SetEntityAmbient(context, Vector2.One);
            Basic.SetInputLayout(context, VertexType.Default);

            GeometryCount += batch.Count;

            foreach (var geom in batch)
            {
                Basic.RenderBoundGeom(context, geom);
            }

            Basic.UnbindResources(context);
        }

        /// <summary>Draws the part of a batch of grass that can be seen, if the GPU knows it.</summary>
        private bool DrawSeenGrass(DeviceContext context, int index, int number, RenderableGeometry geom)
        {
            if (GpuScene == null)
            {
                return false;
            }
            try
            {
                return GpuScene.Culler.DrawGrass(context, index, number, geom);
            }
            catch (Exception ex) when (ex is not DeviceLostException)
            {
                StopGpuDriven(ex);
                return false;
            }
        }

        private void RenderInstancedBatch(DeviceContext context, int index)
        {
            var batch = RenderInstBatches[index];
            var start = GpuScene?.Culler.GetGrassStart(index) ?? -1;
            var number = 0;
            Basic.SetInstanceVars(context, batch.Batch, Math.Max(start, 0));

            if (batch.Renderable.HDModels.Length > 1)
            { }

            foreach (var model in batch.Renderable.HDModels)
            {
                if (model.Geometries.Length > 1)
                { }

                Basic.SetModelVars(context, model);
                foreach (var geom in model.Geometries)
                {
                    if (Basic.SetInputLayout(context, geom.VertexType))
                    {
                        Basic.SetGeomVars(context, geom);
                        if ((start >= 0) && DrawSeenGrass(context, index, number++, geom))
                        {
                            continue;
                        }
                        Basic.SetInputLayout(context, geom.VertexType); //the shader may be another one now
                        geom.RenderInstanced(context, batch.Batch.InstanceCount);
                    }
                }
            }
        }



        public void Enqueue(ref RenderableGeometryInst geom)
        {
            if ((geom.Inst.GpuInstance != null) && (GpuScene != null) && GpuScene.TryDraw(geom.Inst.GpuInstance, geom.Geom))
            {
                return;
            }

            var (b, key) = GetBatchKey(geom.Geom);
            var batch = GetBatch(b, key);
            batch.Geometries.Add(geom);
            if (keepsKeys)
            {
                batch.Keys.Add(WorldKey);
            }
        }
        /// <summary>Which batch a geometry is drawn in.</summary>
        internal static (int, ShaderKey) GetBatchKey(RenderableGeometry geom)
        {
            var shader = geom.DrawableGeom?.Shader;

            var b = (shader!=null) ? shader.RenderBucket : 0; //rage render bucket?

            ShaderKey key = new ShaderKey();
            key.ShaderName = (shader!=null) ? shader.Name : new MetaHash(0);
            key.ShaderFile = (shader!=null) ? shader.FileName : new MetaHash(0);
            return (b, key);
        }
        /// <summary>Forgets the batches themselves, and with them the order in which they are drawn.</summary>
        internal void RemoveBatches()
        {
            BatchVersion++;
            foreach (var bucket in RenderBuckets)
            {
                bucket.RemoveBatches();
            }
        }
        /// <summary>Makes the batches that a model is drawn in.</summary>
        internal void AddBatches(Renderable renderable, bool proxies)
        {
            foreach (var model in renderable.HDModels)
            {
                if (!proxies && ((model.Mask & 1) == 0))
                {
                    continue;
                }
                foreach (var geometry in model.Geometries)
                {
                    if ((geometry.DrawableGeom != null) && !geometry.disableRendering)
                    {
                        var (index, key) = GetBatchKey(geometry);
                        GetBatch(index, key);
                    }
                }
            }
        }
        internal ShaderBatch GetBatch(int index, ShaderKey key)
        {
            var bucket = EnsureRenderBucket(index);
            if (!bucket.Batches.TryGetValue(key, out var batch))
            {
                batch = new ShaderBatch(key);
                bucket.Batches.Add(key, batch);
            }
            return batch;
        }
        public void Enqueue(ref RenderableLightInst light)
        {
            RenderLights.Add(light);
        }
        public void Enqueue(ref RenderableBoundGeometryInst geom)
        {
            RenderBoundGeoms.Add(geom);
        }
        public void Enqueue(ref RenderableInstanceBatchInst batch)
        {
            RenderInstBatches.Add(batch);
        }
        public void Enqueue(RenderableLODLights lights)
        {
            RenderLODLights.Add(lights);
        }
        public void Enqueue(RenderableDistantLODLights lights)
        {
            RenderDistLODLights.Add(lights);
        }
        public void Enqueue(RenderablePathBatch paths)
        {
            RenderPathBatches.Add(paths);
        }
        public void Enqueue(RenderableWaterQuad waterquad)
        {
            RenderWaterQuads.Add(waterquad);
        }


        public ShaderRenderBucket EnsureRenderBucket(int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            while (index >= RenderBuckets.Count)
            {
                RenderBuckets.Add(new ShaderRenderBucket(RenderBuckets.Count));
            }
            return RenderBuckets[index];
        }


        private void SetShaderRenderModeParams()
        {
            Basic.RenderMode = RenderMode;
            Basic.RenderVertexColourIndex = RenderVertexColourIndex;
            Basic.RenderTextureCoordIndex = RenderTextureCoordIndex;
            Basic.RenderTextureSamplerCoord = RenderTextureSamplerCoord;
            Basic.RenderTextureSampler = RenderTextureSampler;
            Basic.AnisotropicFilter = AnisotropicFiltering;
            Clouds.AnisotropicFilter = AnisotropicFiltering;
            Water.RenderMode = RenderMode;
            Water.RenderVertexColourIndex = RenderVertexColourIndex;
            Water.RenderTextureCoordIndex = RenderTextureCoordIndex;
            Water.RenderTextureSamplerCoord = RenderTextureSamplerCoord;
            Water.RenderTextureSampler = RenderTextureSampler;
            Water.AnisotropicFilter = AnisotropicFiltering;
            Terrain.RenderMode = RenderMode;
            Terrain.RenderVertexColourIndex = RenderVertexColourIndex;
            Terrain.RenderTextureCoordIndex = RenderTextureCoordIndex;
            Terrain.RenderTextureSamplerCoord = RenderTextureSamplerCoord;
            Terrain.RenderTextureSampler = RenderTextureSampler;
            Terrain.AnisotropicFilter = AnisotropicFiltering;
        }



        public void ClearDepth(DeviceContext context, bool firstpass = true)
        {
            if ((HDR != null) && firstpass)
            {
                HDR.ClearDepth(context);
            }
            else
            {
                DXMan.ClearDepth(context);
            }
        }
        public void SetRasterizerMode(DeviceContext context, RasterizerMode mode)
        {
            switch (mode)
            {
                default:
                case RasterizerMode.Solid:
                    context.Rasterizer.State = rsSolid;
                    break;
                case RasterizerMode.Wireframe:
                    context.Rasterizer.State = rsWireframe;
                    break;
                case RasterizerMode.SolidDblSided:
                    context.Rasterizer.State = rsSolidDblSided;
                    break;
                case RasterizerMode.WireframeDblSided:
                    context.Rasterizer.State = rsWireframeDblSided;
                    break;
            }
        }
        public void SetDepthStencilMode(DeviceContext context, DepthStencilMode mode)
        {
            switch (mode)
            {
                default:
                case DepthStencilMode.Enabled:
                    context.OutputMerger.DepthStencilState = dsEnabled;
                    break;
                case DepthStencilMode.DisableWrite:
                    context.OutputMerger.DepthStencilState = dsDisableWrite;
                    break;
                case DepthStencilMode.DisableComp:
                    context.OutputMerger.DepthStencilState = dsDisableComp;
                    break;
                case DepthStencilMode.DisableAll:
                    context.OutputMerger.DepthStencilState = dsDisableAll;
                    break;
            }
        }
        public void SetDefaultBlendState(DeviceContext context)
        {
            context.OutputMerger.BlendState = bsDefault;
        }
        public void SetAlphaBlendState(DeviceContext context)
        {
            context.OutputMerger.BlendState = bsAlpha;
        }
        public void SetAddBlendState(DeviceContext context)
        {
            context.OutputMerger.BlendState = bsAdd;
        }
        public void SetCompositeBlendState(DeviceContext context)
        {
            context.OutputMerger.BlendState = bsParticleComposite;
        }
        public void SetScreenBlendState(DeviceContext context)
        {
            context.OutputMerger.BlendState = bsParticleScreen;
        }

        public void OnWindowResize(int w, int h)
        {
            Width = w;
            Height = h;
            if (DefScene != null)
            {
                DefScene.OnWindowResize(DXMan);
            }
            if (HDR != null)
            {
                HDR.OnWindowResize(DXMan);
            }
            if (Outline != null)
            {
                Outline.OnWindowResize(w, h);
            }
        }
    }

    public enum RasterizerMode
    {
        Solid = 1,
        Wireframe = 2,
        SolidDblSided = 3,
        WireframeDblSided = 4,
    }
    public enum DepthStencilMode
    {
        Enabled = 1,
        DisableWrite = 2,
        DisableComp = 3,
        DisableAll = 4,
    }


    public struct ShaderKey : IEquatable<ShaderKey>
    {
        public MetaHash ShaderName;
        public MetaHash ShaderFile;

        public readonly bool Equals(ShaderKey other) =>
            ShaderName.Hash == other.ShaderName.Hash && ShaderFile.Hash == other.ShaderFile.Hash;

        public override readonly bool Equals(object? obj) => obj is ShaderKey other && Equals(other);

        public override readonly int GetHashCode() => HashCode.Combine(ShaderName.Hash, ShaderFile.Hash);

        public override string ToString()
        {
            return ShaderFile.ToString() + ": " + ShaderName.ToString();
        }
    }
    internal enum ShaderFamily
    {
        None,
        Basic,
        Decal,
        Water,
        Water2,
        Alpha,
        Hair,
        ForwardAlpha,
        Glass,
        Cutout,
        GrassFur,
        Terrain,
        Trees,
        TreesLod,
        Cable,
        Cloth,
    }
    public class ShaderRenderBucket
    {
        public int Index;
        public Dictionary<ShaderKey, ShaderBatch> Batches = new Dictionary<ShaderKey, ShaderBatch>();

        public List<ShaderBatch> BasicBatches = new List<ShaderBatch>();
        public List<ShaderBatch> DecalBatches = new List<ShaderBatch>();
        public List<ShaderBatch> WaterBatches = new List<ShaderBatch>();
        public List<ShaderBatch> Water2Batches = new List<ShaderBatch>();
        public List<ShaderBatch> AlphaBatches = new List<ShaderBatch>();
        public List<ShaderBatch> HairBatches = new List<ShaderBatch>();
        public List<ShaderBatch> ForwardAlphaBatches = new List<ShaderBatch>();
        public List<ShaderBatch> GlassBatches = new List<ShaderBatch>();
        public List<ShaderBatch> CutoutBatches = new List<ShaderBatch>();
        public List<ShaderBatch> GrassFurBatches = new List<ShaderBatch>();
        public List<ShaderBatch> TerrainBatches = new List<ShaderBatch>();
        public List<ShaderBatch> TreesBatches = new List<ShaderBatch>();
        public List<ShaderBatch> TreesLodBatches = new List<ShaderBatch>();
        public List<ShaderBatch> CableBatches = new List<ShaderBatch>();
        public List<ShaderBatch> ClothBatches = new List<ShaderBatch>();
        public List<ShaderBatch> VehicleBatches = new List<ShaderBatch>();


        public ShaderRenderBucket(int index)
        {
            Index = index;
        }
        public void Clear()
        {
            foreach (var batch in Batches.Values)
            {
                batch.Clear();
            }
        }

        /// <summary>Forgets the batches themselves, and with them the order in which they are drawn.</summary>
        internal void RemoveBatches()
        {
            foreach (var batch in Batches.Values)
            {
                batch.Removed = true;
            }
            Batches.Clear();
        }

        public void GroupBatches()
        {
            BasicBatches.Clear();
            DecalBatches.Clear();
            WaterBatches.Clear();
            Water2Batches.Clear();
            AlphaBatches.Clear();
            ForwardAlphaBatches.Clear();
            HairBatches.Clear();
            GlassBatches.Clear();
            CutoutBatches.Clear();
            GrassFurBatches.Clear();
            TerrainBatches.Clear();
            TreesBatches.Clear();
            TreesLodBatches.Clear();
            CableBatches.Clear();
            ClothBatches.Clear();
            VehicleBatches.Clear();

            foreach (var kvp in Batches)
            {
                if (kvp.Value.IsEmpty)
                {
                    continue;
                }

                GetBatches(GetFamily(kvp.Key.ShaderFile.Hash, (byte)Index))?.Add(kvp.Value);
            }
        }

        /// <summary>Which pass draws a geometry.</summary>
        internal static ShaderFamily GetFamily(uint shaderFile, byte bucket)
        {
            return GetFamily(shaderFile, bucket, out _);
        }

        /// <param name="known">False if the shader is none of the game's, and drawn like most others for lack of something better.</param>
        internal static ShaderFamily GetFamily(uint shaderFile, byte bucket, out bool known)
        {
            known = true;
            uint alphaMode = MaterialAlpha.Mode(shaderFile, bucket);
            var b = ShaderFamily.None;
            switch (shaderFile)
            {
                #region default batches
                case 0://default
                case 413996436://{default.sps}
                case 1581835696://{default_um.sps}
                case 200682448://{default_tnt.sps}
                case 1891750326://{default_spec.sps}
                case 3080824371://{default_detail.sps}
                case 3939256279://{default_terrain_wet.sps}
                case 2948410525://{normal.sps}
                case 3326705511://{normal_um.sps}
                case 1891558834://{normal_pxm.sps}
                case 3348158737://{normal_pxm_tnt.sps}
                case 346521853://{normal_spec.sps}
                case 1092618307://{normal_spec_dpm.sps}
                case 505619005://{normal_spec_detail.sps}
                case 10880875://{normal_spec_detail_tnt.sps}
                case 3376941572://{normal_spec_detail_dpm_tnt.sps}
                case 1315370658://{normal_spec_detail_dpm.sps}
                case 4246136089://{normal_spec_detail_dpm_vertdecal_tnt.sps}
                case 810202407://{normal_spec_tnt.sps}
                case 2121232575://{normal_spec_tnt_pxm.sps}
                case 1489449972://{normal_spec_pxm.sps}
                case 1117835835://{normal_spec_pxm_tnt.sps}
                case 3085209681://{normal_spec_um.sps}
                case 1332909972://{normal_spec_emissive.sps}
                case 3424303599://{normal_spec_reflect.sps}
                case 2072061694://{normal_spec_reflect_emissivenight.sps}
                case 3564197994://{normal_spec_cubemap_reflect.sps}
                case 1808536605://{normal_detail.sps}
                case 557170358://{normal_detail_dpm.sps}
                case 3420295952://{normal_diffspec.sps}
                case 559317884://{normal_diffspec_detail_dpm_tnt.sps}
                case 2735427639://{normal_diffspec_detail_dpm.sps}
                case 1845339284://{normal_diffspec_detail.sps}
                case 601788410://{normal_diffspec_detail_tnt.sps}
                case 3756536307://{normal_diffspec_tnt.sps}
                case 2988770526://{normal_tnt.sps}
                case 1728634142://{normal_tnt_pxm.sps}
                case 3362038760://{normal_terrain_wet.sps}
                case 1685791092://{normal_reflect.sps}
                case 2626821864://{normal_cubemap_reflect.sps}
                case 2635608835://{emissive.sps}
                case 443538781://{emissive_clip.sps}
                case 2049580179://{emissive_speclum.sps}
                case 1193295596://{emissive_tnt.sps}
                case 1434302180://{emissivenight.sps}
                case 1897917258://{emissivenight_geomnightonly.sps}
                case 140448747://{emissivestrong.sps}
                case 2247429097://{spec.sps}
                case 1396339721://{spec_const.sps}
                case 689627308://{spec_tnt.sps}
                case 873285799://{spec_reflect.sps}
                case 3634763545://{reflect.sps}
                case 1658580369://{mirror_default.sps}
                case 129155404://{mirror_crack.sps}
                case 2067933913://{parallax.sps}
                case 1084945164://{parallax_specmap.sps}
                case 3052800384://{blend_2lyr.sps}
                case 154074948://{spec_twiddle_tnt.sps}
                case 14185869://{weapon_normal_spec_tnt.sps}
                    b = ShaderFamily.Basic;
                    break;
                #endregion
                #region cloth batches
                case 1106229739://{cloth_default.sps}
                case 1800418130://{cloth_normal_spec.sps}
                case 476099326://{cloth_spec_cutout.sps}
                case 170694389://{cloth_normal_spec_cutout.sps}
                case 38543133://{cloth_normal_spec_tnt.sps}
                    b = ShaderFamily.Cloth;
                    break;
                #endregion
                #region cutout batches
                case 2219447268://{cutout_fence.sps}
                case 3091995132://{cutout_fence_normal.sps}
                    b = ShaderFamily.Cutout;
                    break;
                case 1530399584://{cutout.sps}
                case 3190732435://{cutout_um.sps}
                case 3959636627://{cutout_tnt.sps}
                case 3187789425://{cutout_hard.sps}
                case 3339370144://{cutout_spec_tnt.sps}
                case 1264076685://{normal_cutout.sps}
                case 46387092://{normal_cutout_tnt.sps}
                case 748520668://{normal_cutout_um.sps}
                case 807996366://{normal_spec_cutout.sps}
                case 3300978494://{normal_spec_cutout_tnt.sps}
                case 582493193://{trees_lod.sps}
                case 2322653400://{trees.sps}
                case 3334613197://{trees_tnt.sps}
                case 3192134330://{trees_normal.sps}
                case 1224713457://{trees_normal_spec.sps}
                case 1229591973://{trees_normal_spec_tnt.sps}
                case 4265705004://{trees_normal_diffspec.sps}
                case 2245870123://{trees_normal_diffspec_tnt.sps}
                    b = ShaderFamily.Trees;
                    break;
                #endregion
                #region alpha batches
                case 2021887493://{normal_spec_alpha.sps}
                case 1086592620://{normal_spec_reflect_alpha.sps}
                case 1436689415://{normal_spec_reflect_emissivenight_alpha.sps}
                case 4237650253://{normal_spec_screendooralpha.sps}
                case 1564459451://{normal_alpha.sps}
                case 763839200://{normal_reflect_alpha.sps}
                case 179247185://{emissive_alpha.sps}
                case 1314864030://{emissive_alpha_tnt.sps}
                case 1478174766://{emissive_additive_alpha.sps}
                case 3733846327://{emissivenight_alpha.sps}
                case 3174327089://{emissivestrong_alpha.sps}
                case 257450439://{spec_alpha.sps}
                case 2116642565://{spec_reflect_alpha.sps}
                case 298255408://{alpha.sps}
                case 181295180://{reflect_alpha.sps}
                case 1896243360://{normal_screendooralpha.sps}
                case 3724703640://{spec_screendooralpha.sps}
                case 2161953435://{cloth_spec_alpha.sps} //alpha cloth is ok in alpha batch for now...
                case 3203310712://{cloth_normal_spec_alpha.sps}
                    b = ShaderFamily.Alpha;
                    break;
                #endregion
                #region water batches
                case 1529202445://{water_river.sps}
                case 4064804434://{water_riverlod.sps}
                case 2871265627://{water_riverocean.sps}
                case 1507348828://{water_rivershallow.sps}
                case 3945561843://{water_fountain.sps}
                case 4234404348://{water_shallow.sps}
                    b = ShaderFamily.Water;
                    break;
                case 1077877097://{water_poolenv.sps}
                case 3053856997://{water_riverfoam.sps}
                case 3066724854://{water_terrainfoam.sps}
                case 1471966282://{water_decal.sps} (should this be in decal batch?)
                    b = ShaderFamily.Water2;
                    break;
                #endregion
                #region glass batches
                case 3928756789://{glass.sps}
                case 4018753208://{glass_pv.sps}
                case 2800545026://{glass_pv_env.sps}
                case 1263059426://{glass_env.sps}
                case 3398951093://{glass_spec.sps}
                case 1520288031://{glass_reflect.sps}
                case 3924045432://{glass_emissive.sps}
                case 837003310://{glass_emissivenight.sps}
                case 485710087://{glass_emissivenight_alpha.sps}
                case 1359281054://{glass_breakable.sps}
                case 4237090538://{glass_breakable_screendooralpha.sps}
                case 430314084://{glass_displacement.sps}
                case 2866652360://{glass_normal_spec_reflect.sps}
                case 2055615352://{glass_emissive_alpha.sps}
                    b = ShaderFamily.Glass;
                    break;
                #endregion
                #region decal batches
                case 3140040342://{decal.sps}
                case 1093522222://{decal_tnt.sps}
                case 3948167519://{decal_glue.sps}
                case 3880384844://{decal_spec_only.sps}
                case 341123999://{decal_normal_only.sps}
                case 2918136469://{decal_emissive_only.sps}
                case 2698880237://{decal_emissivenight_only.sps}
                case 600733812://{decal_amb_only.sps}
                case 1145906525://{normal_decal.sps}
                case 1342302630://{normal_decal_pxm.sps}
                case 2269053854://{normal_decal_pxm_tnt.sps}
                case 108580378://{normal_decal_tnt.sps}
                case 2189252961://{normal_spec_decal.sps}
                case 992110385://{normal_spec_decal_detail.sps}
                case 941334042://{normal_spec_decal_nopuddle.sps}
                case 2739041469://{normal_spec_decal_tnt.sps}
                case 3606424483://{normal_spec_decal_pxm.sps}
                case 2842248626://{spec_decal.sps}
                case 3717415672://{spec_reflect_decal.sps}
                case 2457676400://{reflect_decal.sps}
                case 2655725442://{decal_dirt.sps}
                case 2706821972://{mirror_decal.sps}
                case 1851110504://{distance_map.sps}
                    b = ShaderFamily.Decal;
                    break;
                #endregion
                #region trees batches
                case 4113118754://{trees_lod2.sps}
                    b = ShaderFamily.TreesLod;
                    break;
                #endregion
                #region terrain batches
                case 2131453483://{terrain_cb_w_4lyr.sps}
                case 404312839://{terrain_cb_w_4lyr_lod.sps}
                case 1196319128://{terrain_cb_w_4lyr_spec.sps}
                case 1539365454://{terrain_cb_w_4lyr_spec_pxm.sps}
                case 2415127391://{terrain_cb_w_4lyr_pxm_spm.sps}
                case 4024079163://{terrain_cb_w_4lyr_pxm.sps}
                case 1437909171://{terrain_cb_w_4lyr_cm_pxm.sps}
                case 1185891401://{terrain_cb_w_4lyr_cm_tnt.sps} //golf
                case 3254053796://{terrain_cb_w_4lyr_cm_pxm_tnt.sps} //golf
                case 1567099655://{terrain_cb_w_4lyr_cm.sps}
                case 3908107877://{terrain_cb_w_4lyr_2tex.sps}
                case 341330913://{terrain_cb_w_4lyr_2tex_blend.sps}
                case 673057355://{terrain_cb_w_4lyr_2tex_blend_lod.sps}
                case 1046220944://{terrain_cb_w_4lyr_2tex_blend_pxm.sps}
                case 2344506399://{terrain_cb_w_4lyr_2tex_blend_pxm_spm.sps}
                case 3444846649://{terrain_cb_w_4lyr_2tex_pxm.sps}
                case 3369161623://{terrain_cb_4lyr.sps}
                case 1003015712://{terrain_cb_w_4lyr_spec_int_pxm.sps}
                case 1927591706://{terrain_cb_w_4lyr_spec_int.sps}
                case 3550605441://{terrain_cb_4lyr_lod.sps} //TODO! (used in custom stuff...)
                    b = ShaderFamily.Terrain;
                    break;
                #endregion
                #region cable batches
                case 3854885487://{cable.sps}
                    b = ShaderFamily.Cable;
                    break;
                #endregion
                #region vehicle batches
                case 753908000://{vehicle_basic.sps}
                case 1107511867://{vehicle_generic.sps}
                case 3274951810://{vehicle_paint1.sps}
                case 1009159769://{vehicle_paint2.sps}
                case 2045642561://{vehicle_paint3.sps}
                case 1534086746://{vehicle_paint3_enveff.sps}
                case 4262329590://{vehicle_paint4.sps}
                case 60950417://{vehicle_paint4_enveff.sps}
                case 249472155://{vehicle_paint5_enveff.sps}
                case 354168229://{vehicle_paint6_enveff.sps}
                case 617726044://{vehicle_mesh.sps}
                case 1138799003://{vehicle_mesh2_enveff.sps}
                case 2162256878://{vehicle_tire.sps}
                case 1337209217://{vehicle_tire_emissive.sps}
                case 3106021319://{vehicle_interior.sps}
                case 2837548125://{vehicle_interior2.sps}
                case 2094873540://{vehicle_shuts.sps}
                case 2405328911://{vehicle_licenseplate.sps}
                case 2226589567://{vehicle_lights.sps}
                case 364912658://{vehicle_lightsemissive.sps}
                case 3030872505://{vehicle_emissive_opaque.sps}
                case 1930196358://{vehicle_emissive_alpha.sps}
                case 146667297://{vehicle_badges.sps}
                case 4162395624://{vehicle_dash_emissive.sps}
                case 254152173://{vehicle_dash_emissive_opaque.sps}
                case 3355845283://{vehicle_detail2.sps}
                case 4097152976://{vehicle_track.sps}
                case 4268056926://{vehicle_track2.sps}
                case 3631243954://{vehicle_blurredrotor.sps}
                case 457610770://{vehicle_nosplash.sps}
                case 3621563260://{vehicle_nowater.sps}
                case 430888562://{vehicle_paint8.sps}
                case 4118002252://{vehicle_paint9.sps}
                case 158342452://{vehicle_detail.sps}
                case 482429992://{vehicle_track_emissive.sps}
                    b = ShaderFamily.Basic;
                    break;
                case 1041778472://{vehicle_decal.sps}
                case 1462664157://{vehicle_decal2.sps}
                case 15603050://{vehicle_blurredrotor_emissive.sps}
                    b = ShaderFamily.Decal;
                    break;
                case 3096299666://{vehicle_vehglass.sps}
                case 588619930://{vehicle_vehglass_inner.sps}
                    b = ShaderFamily.Glass;
                    break;
                case 3986926894://{vehicle_cloth.sps}
                    b = ShaderFamily.Cloth;
                    break;
                case 2617558500://{vehicle_cutout.sps}
                    b = ShaderFamily.Cutout;
                    break;
                #endregion
                #region grass_fur batches
                case 3333227093://{grass_fur.sps}
                case 4256676773://{grass_fur_mask.sps}
                    b = ShaderFamily.GrassFur;
                    break;

                case 83630553://{cpv_only.sps}
                case 1238547107://{decal_shadow_only.sps}
                case 1695474112://{trees_shadow_proxy.sps}
                    break; //should add this to a shadowproxies group.. but currently don't draw.
                #endregion
                #region TODO/clouds batches
                case 4103916155://{clouds_animsoft.sps}
                case 1097000161://{clouds_altitude.sps}
                case 1481470665://{clouds_soft.sps}
                case 2184108982://{clouds_fast.sps}
                case 4192928948://{clouds_anim.sps}
                    b = ShaderFamily.Basic; //todo: correct batched cloud rendering...
                    break;
                #endregion

                default:
                    b = ShaderFamily.Basic;
                    known = false;
                    break;
            }

            // Select the shader family first, then let the material bucket select
            // coverage/blending. Never move water, terrain or trees to BasicShader.
            if (b == ShaderFamily.Basic || b == ShaderFamily.Cutout || b == ShaderFamily.Cloth ||
                b == ShaderFamily.Alpha || b == ShaderFamily.Glass || b == ShaderFamily.Decal)
            {
                if (alphaMode == 2 || alphaMode == 4) b = ShaderFamily.ForwardAlpha;
                else if (alphaMode == 1) b = ShaderFamily.Cutout;
                else if (alphaMode == 3)
                {
                    // Preserve double-sided cloth/cutout geometry while disabling alpha.
                    if (b != ShaderFamily.Cutout && b != ShaderFamily.Cloth) b = ShaderFamily.Basic;
                }
                else if (bucket == 2) b = ShaderFamily.Decal;
            }

            if (shaderFile == 100720695) b = ShaderFamily.Hair;

            return b;
        }

        /// <summary>The families that cast shadows, in the order they are drawn. Not all of ForwardAlpha does.</summary>
        internal static readonly ShaderFamily[] ShadowFamilies =
        [
            ShaderFamily.Basic, ShaderFamily.Terrain, ShaderFamily.Cable, ShaderFamily.Cutout,
            ShaderFamily.Hair, ShaderFamily.Trees, ShaderFamily.Cloth, ShaderFamily.ForwardAlpha,
        ];

        internal static bool CastsShadow(uint shaderFile, byte bucket)
        {
            var family = GetFamily(shaderFile, bucket);
            return Array.IndexOf(ShadowFamilies, family) >= 0 && (family != ShaderFamily.ForwardAlpha || MaterialAlpha.Mode(shaderFile, bucket) == 4);
        }

        internal List<ShaderBatch>? GetBatches(ShaderFamily family) => family switch
        {
            ShaderFamily.Basic => BasicBatches,
            ShaderFamily.Decal => DecalBatches,
            ShaderFamily.Water => WaterBatches,
            ShaderFamily.Water2 => Water2Batches,
            ShaderFamily.Alpha => AlphaBatches,
            ShaderFamily.Hair => HairBatches,
            ShaderFamily.ForwardAlpha => ForwardAlphaBatches,
            ShaderFamily.Glass => GlassBatches,
            ShaderFamily.Cutout => CutoutBatches,
            ShaderFamily.GrassFur => GrassFurBatches,
            ShaderFamily.Terrain => TerrainBatches,
            ShaderFamily.Trees => TreesBatches,
            ShaderFamily.TreesLod => TreesLodBatches,
            ShaderFamily.Cable => CableBatches,
            ShaderFamily.Cloth => ClothBatches,
            _ => null, //not drawn
        };
    }
    public class ShaderBatch
    {
        public ShaderKey Key;
        /// <summary>What the CPU draws one by one.</summary>
        public List<RenderableGeometryInst> Geometries = new List<RenderableGeometryInst>();

        /// <summary>What the GPU scene draws.</summary>
        internal readonly List<ItemRow> Draws = [];
        /// <summary>Where the draws belong among the geometries, and which of them can be drawn at once.</summary>
        internal readonly List<DrawRun> Runs = [];
        /// <summary>Place of the first draw among all commands of the frame.</summary>
        internal int FirstCommand;
        internal bool Removed;

        // when the GPU picks what is drawn, see GpuWorld
        /// <summary>For each of the geometries where it belongs among what the GPU draws.</summary>
        internal readonly List<int> Keys = [];
        /// <summary>Number of the batch on the GPU, or -1.</summary>
        internal int WorldIndex = -1;
        internal GpuShape? WorldShape;
        /// <summary>Meshes of loaded entities that belong into the batch, and as many can be drawn at most.</summary>
        internal int Resident;
        /// <summary>For each page the number of meshes of the batch in those before it.</summary>
        internal int[] PageParts = [];
        internal int PagePartsVersion = -1;

        internal int Count => Geometries.Count + Draws.Count;
        internal bool IsEmpty => Geometries.Count == 0 && Runs.Count == 0;

        public ShaderBatch(ShaderKey key)
        {
            Key = key;
        }

        public void Clear()
        {
            Geometries.Clear();
            Keys.Clear();
            Draws.Clear();
            Runs.Clear();
        }

        private readonly List<RenderableGeometryInst> later = [];

        /// <summary>Leaves only what comes before the world.</summary>
        internal void RemoveWorld()
        {
            Runs.Clear();
            var first = CountUntil(GpuWorld.KeyBefore);
            var last = CountUntil(GpuWorld.KeyAfter - 1);
            later.Clear();
            later.AddRange(CollectionsMarshal.AsSpan(Geometries)[last..]);
            Geometries.RemoveRange(first, Geometries.Count - first);
            Keys.RemoveRange(first, Keys.Count - first);
        }

        /// <summary>Adds again what comes after the world.</summary>
        internal void AddLater()
        {
            foreach (ref var geometry in CollectionsMarshal.AsSpan(later))
            {
                Geometries.Add(geometry);
                Keys.Add(GpuWorld.KeyAfter);
            }
            later.Clear();
        }

        /// <summary>How many geometries belong to a place or one before that.</summary>
        internal int CountUntil(int key)
        {
            var count = 0;
            while (count < Keys.Count && Keys[count] <= key)
            {
                count++;
            }
            return count;
        }

        internal void AddDraw(ItemRow draw, GpuShape shape)
        {
            var runs = CollectionsMarshal.AsSpan(Runs);
            if (runs.Length > 0 && runs[^1].Before == Geometries.Count && runs[^1].Shape == shape)
            {
                runs[^1].Count++;
            }
            else
            {
                Runs.Add(new DrawRun { Before = Geometries.Count, First = Draws.Count, Count = 1, Shape = shape });
            }
            Draws.Add(draw);
        }

        /// <summary>Puts the draws of the GPU scene among the geometries, where they would have been without it.</summary>
        internal void TakeBack(GpuScene scene)
        {
            if (Draws.Count == 0)
            {
                return;
            }
            var all = new List<RenderableGeometryInst>(Count);
            var next = 0;
            foreach (var run in Runs)
            {
                all.AddRange(CollectionsMarshal.AsSpan(Geometries)[next..run.Before]);
                next = run.Before;
                foreach (var draw in CollectionsMarshal.AsSpan(Draws).Slice(run.First, run.Count))
                {
                    all.Add(scene.GetGeometry(draw));
                }
            }
            all.AddRange(CollectionsMarshal.AsSpan(Geometries)[next..]);
            Geometries = all;
            Draws.Clear();
            Runs.Clear();
        }

    }

    /// <summary>Draws of a batch that follow each other and are of the same kind.</summary>
    internal struct DrawRun
    {
        /// <summary>Geometries on the CPU that are drawn before this.</summary>
        public int Before;
        /// <summary>First of the draws, and with that also the number of those before this. Or the list, if the GPU picks.</summary>
        public int First;
        /// <summary>Or how many there can be, if the GPU picks.</summary>
        public int Count;
        public GpuShape Shape;
        /// <summary>If the GPU picks: the key of the last geometry before this.</summary>
        public int After;
    }


    public class ShaderGlobalLights
    {
        public Color4 InteriorAmbientUp;
        public Color4 InteriorAmbientDown;
        public Weather? Weather;
        public ShaderGlobalLightParams Params;
        public Vector3 CurrentSunDir;
        public Vector3 CurrentMoonDir;
        public Vector3 MoonAxis;
        public bool HdrEnabled;
        public float HdrIntensity;
        public bool SpecularEnabled;
    }
    public struct ShaderGlobalLightParams
    {
        public Vector3 LightDir;
        public float LightHdr; //global intensity
        public Color4 LightDirColour;
        public Color4 LightDirAmbColour; // RGB: intensity-scaled colour; A: timecycle bounce blend
        public Color4 LightNaturalAmbUp;
        public Color4 LightNaturalAmbDown;
        public Color4 LightArtificialAmbUp;
        public Color4 LightArtificialAmbDown;
    }


}
