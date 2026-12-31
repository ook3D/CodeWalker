using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;
using CodeWalker.Rendering.Direct3D12;
using System.IO;
using CodeWalker.GameFiles;
using CodeWalker.World;
using SharpDX;
using SharpDX.Mathematics.Interop;

namespace CodeWalker.Rendering
{

    public struct DeferredLightVSVars
    {
        public Matrix ViewProj;
        public Vector4 CameraPos;
        public uint LightType; //0=directional, 1=Point, 2=Spot, 4=Capsule
        public uint IsLOD; //useful or not?
        public uint LightHourMask;
        public uint Pad1;
    }
    public struct DeferredLightPSVars
    {
        public ShaderGlobalLightParams GlobalLights;
        public Matrix ViewProjInv;
        public Vector4 CameraPos;
        public uint EnableShadows;
        public uint RenderMode;//0=default, 1=normals, 2=tangents, 3=colours, 4=texcoords, 5=diffuse, 6=normalmap, 7=spec, 8=direct
        public uint RenderModeIndex; //colour/texcoord index
        public uint RenderSamplerCoord; //which texcoord to use in single texture mode
        public uint LightType; //0=directional, 1=Point, 2=Spot, 4=Capsule
        public uint IsLOD; //useful or not?
        public uint SampleCount;//for MSAA
        public float SampleMult;//for MSAA
        public Color4 InteriorAmbientUp;
        public Color4 InteriorAmbientDown;
    }
    public struct DeferredLightInstVars
    {
        public Vector3 InstPosition;
        public float InstIntensity;
        public Vector3 InstColour;
        public float InstFalloff;
        public Vector3 InstDirection;
        public float InstFalloffExponent;
        public Vector3 InstTangentX;
        public float InstConeInnerAngle;
        public Vector3 InstTangentY;
        public float InstConeOuterAngle;
        public Vector3 InstCapsuleExtent;
        public uint InstType;
        public Vector3 InstCullingPlaneNormal;
        public float InstCullingPlaneOffset;
        public uint InstCullingPlaneEnable;
        public uint InstTextureEnable;
        public uint InstUnused2;
        public uint InstUnused3;
    }

    public struct DeferredSSAAPSVars
    {
        public uint SampleCount;
        public float SampleMult;
        public float TexelSizeX;
        public float TexelSizeY;
    }


    public class DeferredScene
    {

        public GpuMultiTexture? GBuffers; // diffuse, normals, specular, irradiance
        public GpuTexture? SceneColour; //final scene colour buffer

        SamplerState SampleStatePoint;
        SamplerState SampleStateLinear;
        BlendState BlendState;
        long WindowSizeVramUsage = 0;
        int Width = 0;
        int Height = 0;
        ViewportF Viewport;

        VertexShader DirLightVS;
        PixelShader DirLightPS;
        PixelShader? DirLightMSPS;
        VertexShader LodLightVS;
        PixelShader LodLightPS;
        PixelShader? LodLightMSPS;
        VertexShader LightVS;
        PixelShader LightPS;
        PixelShader? LightMSPS;
        LightCone LightCone;
        UnitSphere LightSphere;
        UnitCapsule LightCapsule;
        UnitQuad LightQuad;
        InputLayout LightQuadLayout;


        GpuVarsBuffer<DeferredLightVSVars> LightVSVars;
        GpuVarsBuffer<DeferredLightPSVars> LightPSVars;
        GpuVarsBuffer<DeferredLightInstVars> LightInstVars;



        VertexShader FinalVS;
        PixelShader SSAAPS;
        GpuVarsBuffer<DeferredSSAAPSVars> SSAAPSVars;
        public int SSAASampleCount = 1;


        public int MSAASampleCount = 4;

        //set when the scene is to be upscaled to the back buffer size. The upscaler does the antialiasing then
        public Size2? RenderSize { get; private set; }
        private int SampleCount => RenderSize.HasValue ? 1 : MSAASampleCount;




        public long VramUsage
        {
            get
            {
                return WindowSizeVramUsage;
            }
        }



        public DeferredScene(DXManager dxman)
        {
            var device = dxman.device ?? throw new InvalidOperationException("Graphics device is not initialized.");

            byte[] bDirLightVS = PathUtil.ReadAllBytes("Shaders\\DirLightVS.cso");
            byte[] bDirLightPS = PathUtil.ReadAllBytes("Shaders\\DirLightPS.cso");
            byte[] bDirLightMSPS = PathUtil.ReadAllBytes("Shaders\\DirLightPS_MS.cso");
            byte[] bLodLightVS = PathUtil.ReadAllBytes("Shaders\\LodLightsVS.cso");
            byte[] bLodLightPS = PathUtil.ReadAllBytes("Shaders\\LodLightsPS.cso");
            byte[] bLodLightMSPS = PathUtil.ReadAllBytes("Shaders\\LodLightsPS_MS.cso");
            byte[] bLightVS = PathUtil.ReadAllBytes("Shaders\\LightVS.cso");
            byte[] bLightPS = PathUtil.ReadAllBytes("Shaders\\LightPS.cso");
            byte[] bLightMSPS = PathUtil.ReadAllBytes("Shaders\\LightPS_MS.cso");
            byte[] bFinalVS = PathUtil.ReadAllBytes("Shaders\\PPFinalPassVS.cso");
            byte[] bSSAAPS = PathUtil.ReadAllBytes("Shaders\\PPSSAAPS.cso");

            DirLightVS = new VertexShader(device, bDirLightVS);
            DirLightPS = new PixelShader(device, bDirLightPS);
            LodLightVS = new VertexShader(device, bLodLightVS);
            LodLightPS = new PixelShader(device, bLodLightPS);
            LightVS = new VertexShader(device, bLightVS);
            LightPS = new PixelShader(device, bLightPS);

            try
            {
                //error could happen here if the device isn't supporting feature level 10.1
                DirLightMSPS = new PixelShader(device, bDirLightMSPS);
                LodLightMSPS = new PixelShader(device, bLodLightMSPS);
                LightMSPS = new PixelShader(device, bLightMSPS);
            }
            catch
            {
                MSAASampleCount = 1; //can't do MSAA without at least 10.1 support
            }


            LightCone = new LightCone(device, bLodLightVS, 2);
            LightSphere = new UnitSphere(device, bLodLightVS, 3, true);
            LightCapsule = new UnitCapsule(device, bLodLightVS, 4, false);
            LightQuad = new UnitQuad(device, true);
            LightQuadLayout = new InputLayout(device, bDirLightVS, new[]
            {
                new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                new InputElement("TEXCOORD", 0, Format.R32G32_Float, 16, 0),
            });

            LightVSVars = new GpuVarsBuffer<DeferredLightVSVars>(device);
            LightPSVars = new GpuVarsBuffer<DeferredLightPSVars>(device);
            LightInstVars = new GpuVarsBuffer<DeferredLightInstVars>(device);


            FinalVS = new VertexShader(device, bFinalVS);
            SSAAPS = new PixelShader(device, bSSAAPS);

            SSAAPSVars = new GpuVarsBuffer<DeferredSSAAPSVars>(device);

            TextureAddressMode a = TextureAddressMode.Clamp;
            Color4 b = new Color4(0.0f, 0.0f, 0.0f, 0.0f);
            Comparison c = Comparison.Always;
            SampleStatePoint = DXUtility.CreateSamplerState(device, a, b, c, Filter.MinMagMipPoint, 0, 1.0f, 1.0f, 0.0f);
            SampleStateLinear = DXUtility.CreateSamplerState(device, a, b, c, Filter.MinMagMipLinear, 0, 1.0f, 1.0f, 0.0f);

            BlendState = DXUtility.CreateBlendState(device, false, BlendOperation.Add, BlendOption.One, BlendOption.Zero, BlendOperation.Add, BlendOption.One, BlendOption.Zero, ColorWriteMaskFlags.All);

        }
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DisposeBuffers();

            if (BlendState != null)
            {
                BlendState.Dispose();
            }
            if (SampleStateLinear != null)
            {
                SampleStateLinear.Dispose();
            }
            if (SampleStatePoint != null)
            {
                SampleStatePoint.Dispose();
            }
            if (LightVSVars != null)
            {
                LightVSVars.Dispose();
            }
            if (LightPSVars != null)
            {
                LightPSVars.Dispose();
            }
            if (LightInstVars != null)
            {
                LightInstVars.Dispose();
            }
            if (LightQuadLayout != null)
            {
                LightQuadLayout.Dispose();
            }
            if (LightQuad != null)
            {
                LightQuad.Dispose();
            }
            if (LightCone != null)
            {
                LightCone.Dispose();
            }
            if (LightSphere != null)
            {
                LightSphere.Dispose();
            }
            if (LightCapsule != null)
            {
                LightCapsule.Dispose();
            }
            if (DirLightPS != null)
            {
                DirLightPS.Dispose();
            }
            if (DirLightMSPS != null)
            {
                DirLightMSPS.Dispose();
            }
            if (DirLightVS != null)
            {
                DirLightVS.Dispose();
            }
            if (LodLightPS != null)
            {
                LodLightPS.Dispose();
            }
            if (LodLightMSPS != null)
            {
                LodLightMSPS.Dispose();
            }
            if (LodLightVS != null)
            {
                LodLightVS.Dispose();
            }
            if (LightPS != null)
            {
                LightPS.Dispose();
            }
            if (LightMSPS != null)
            {
                LightMSPS.Dispose();
            }
            if (LightVS != null)
            {
                LightVS.Dispose();
            }
            if (SSAAPSVars != null)
            {
                SSAAPSVars.Dispose();
            }
            if (SSAAPS != null)
            {
                SSAAPS.Dispose();
            }
            if (FinalVS != null)
            {
                FinalVS.Dispose();
            }
        }

        public void SetRenderSize(DXManager dxman, Size2? size)
        {
            if (size != RenderSize)
            {
                RenderSize = size;
                OnWindowResize(dxman);
            }
        }
        public void OnWindowResize(DXManager dxman)
        {
            DisposeBuffers();

            var device = dxman.device ?? throw new InvalidOperationException("Graphics device is not initialized.");



            var backbuffer = dxman.backbuffer ?? throw new InvalidOperationException("Back buffer is not initialized.");
            int uw = Width = RenderSize?.Width ?? (backbuffer.Description.Width * SSAASampleCount);
            int uh = Height = RenderSize?.Height ?? (backbuffer.Description.Height * SSAASampleCount);
            Viewport = new ViewportF();
            Viewport.Width = (float)uw;
            Viewport.Height = (float)uh;
            Viewport.MinDepth = 0.0f;
            Viewport.MaxDepth = 1.0f;
            Viewport.X = 0.0f;
            Viewport.Y = 0.0f;


            GBuffers = new GpuMultiTexture(device, uw, uh, 4, Format.R8G8B8A8_UNorm, true, Format.D32_Float_S8X24_UInt, SampleCount);
            WindowSizeVramUsage += GBuffers.VramUsage;

            Format f = RenderSize.HasValue ? Format.R16G16B16A16_Float : Format.R32G32B32A32_Float;
            SceneColour = new GpuTexture(device, uw, uh, f, 1, 0, true, Format.D32_Float);
            WindowSizeVramUsage += SceneColour.VramUsage;
        }
        public void DisposeBuffers()
        {
            if (GBuffers != null)
            {
                GBuffers.Dispose();
                GBuffers = null;
            }
            if (SceneColour != null)
            {
                SceneColour.Dispose();
                SceneColour = null;
            }
            WindowSizeVramUsage = 0;
        }

        public void Clear(DeviceContext context)
        {
            if (GBuffers == null || SceneColour == null) return;
            GBuffers.Clear(context, new Color4(0.0f, 0.0f, 0.0f, 0.0f));
            SceneColour.Clear(context, new Color4(0.2f, 0.4f, 0.6f, 0.0f));
        }
        public void ClearDepth(DeviceContext context)
        {
            if (GBuffers == null || SceneColour == null) return;
            GBuffers.ClearDepth(context);
            SceneColour.ClearDepth(context);
        }
        public void SetGBuffers(DeviceContext context)
        {
            if (GBuffers == null) return;
            GBuffers.SetRenderTargets(context);
            context.Rasterizer.SetViewport(Viewport);
        }
        public void SetSceneColour(DeviceContext context)
        {
            if (SceneColour == null) return;
            SceneColour.SetRenderTarget(context);
            context.Rasterizer.SetViewport(Viewport);
        }

        public void RenderLights(DeviceContext context, Camera camera, Shadowmap? globalShadows, ShaderGlobalLights globalLights)
        {
            if (GBuffers == null) return;

            //first full-screen directional light pass, for sun/moon
            //discard pixels where scene depth is 0, since nothing was rendered there
            //blend mode: overwrite

            var ps = (SampleCount > 1) ? DirLightMSPS : DirLightPS;

            context.VertexShader.Set(DirLightVS);
            context.PixelShader.Set(ps);

            LightVSVars.Vars.ViewProj = Matrix.Identity;
            LightVSVars.Vars.CameraPos = Vector4.Zero;
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.LightHourMask = 0;
            LightVSVars.Vars.Pad1 = 0;
            LightVSVars.Update(context);
            LightVSVars.SetVSCBuffer(context, 0);

            LightPSVars.Vars.GlobalLights = globalLights.Params;
            LightPSVars.Vars.InteriorAmbientUp = globalLights.InteriorAmbientUp;
            LightPSVars.Vars.InteriorAmbientDown = globalLights.InteriorAmbientDown;
            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = Vector4.Zero;
            LightPSVars.Vars.EnableShadows = (globalShadows != null) ? 1u : 0u;
            LightPSVars.Vars.RenderMode = 0;
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)SampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / SampleCount;
            LightPSVars.Update(context);
            LightPSVars.SetPSCBuffer(context, 0);

            context.PixelShader.SetShaderResources(0, GBuffers.DepthSRV);
            context.PixelShader.SetShaderResources(2, GBuffers.SRVs);

            if (globalShadows != null)
            {
                globalShadows.SetFinalRenderResources(context);
            }

            context.InputAssembler.InputLayout = LightQuadLayout;
            LightQuad.Draw(context);


            context.VertexShader.Set(null);
            context.PixelShader.Set(null);
            context.PixelShader.SetShaderResources(0, null, null, null, null, null, null);
            context.PixelShader.SetSamplers(0, null, null);
        }

        /// <summary>How many indices the volume of a light has.</summary>
        internal int GetIndexCount(LightType type)
        {
            return type switch { LightType.Point => LightSphere.IndexCount, LightType.Spot => LightCone.IndexCount, _ => LightCapsule.IndexCount };
        }

        /// <param name="culler">Has found out which of the lights can be seen, or is null if nobody has.</param>
        /// <param name="failed">Called if it does not work after all. Everything is drawn in any case.</param>
        internal void RenderLights(DeviceContext context, Camera camera, List<RenderableLODLights> lodlights, float timeOfDay, GpuCuller? culler = null, Action<Exception>? failed = null)
        {
            if (GBuffers == null) return;
            
            //instanced rendering of all other lights, using appropriate shapes
            //blend mode: additive

            var ps = (SampleCount > 1) ? LodLightMSPS : LodLightPS;

            context.VertexShader.Set(LodLightVS);
            context.PixelShader.Set(ps);

            LightVSVars.Vars.ViewProj = Matrix.Transpose(camera.ViewProjMatrix);
            LightVSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.LightHourMask = 1u << ((int)timeOfDay % 24);
            LightVSVars.Vars.Pad1 = 0;

            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightPSVars.Vars.EnableShadows = 0;
            LightPSVars.Vars.RenderMode = 0;
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)SampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / SampleCount;

            context.PixelShader.SetShaderResources(0, GBuffers.DepthSRV);
            context.PixelShader.SetShaderResources(2, GBuffers.SRVs);


            foreach (var rll in lodlights)
            {
                foreach (var group in rll.Groups)
                {
                    if (group.Buffer == null)
                    {
                        continue;
                    }

                    LightVSVars.Vars.LightType = (uint)group.Type;
                    LightVSVars.Update(context);
                    LightVSVars.SetVSCBuffer(context, 0);
                    LightPSVars.Vars.LightType = (uint)group.Type;
                    LightPSVars.Update(context);
                    LightPSVars.SetPSCBuffer(context, 0);

                    var draw = culler?.GetLightDraw(group) ?? -1;
                    if (draw >= 0)
                    {
                        try
                        {
                            culler!.AtStep?.Invoke(CullStep.LodLights);
                            var seen = culler.GetLightView(draw);
                            context.VertexShader.SetShaderResources(0, seen);
                            context.PixelShader.SetShaderResources(6, seen);
                            var drawn = group.Type switch
                            {
                                LightType.Point => LightSphere.DrawIndirect(context, culler.Arguments!, draw * IndirectCommands.PlainDrawStride),
                                LightType.Spot => LightCone.DrawIndirect(context, culler.Arguments!, draw * IndirectCommands.PlainDrawStride),
                                _ => LightCapsule.DrawIndirect(context, culler.Arguments!, draw * IndirectCommands.PlainDrawStride),
                            };
                            if (drawn)
                            {
                                continue;
                            }
                        }
                        catch (Exception ex) when (ex is not DeviceLostException)
                        {
                            culler = null;
                            failed?.Invoke(ex);
                        }
                    }

                    context.VertexShader.SetShaderResources(0, group.Buffer.SRV);
                    context.PixelShader.SetShaderResources(6, group.Buffer.SRV);
                    switch (group.Type)
                    {
                        case LightType.Point: LightSphere.DrawInstanced(context, group.Buffer.StructCount); break;
                        case LightType.Spot: LightCone.DrawInstanced(context, group.Buffer.StructCount); break;
                        default: LightCapsule.DrawInstanced(context, group.Buffer.StructCount); break;
                    }
                }
            }


            context.VertexShader.Set(null);
            context.VertexShader.SetShaderResources(0, null, null, null);
            context.PixelShader.Set(null);
            context.PixelShader.SetShaderResources(0, null, null, null, null, null, null, null);
            context.PixelShader.SetSamplers(0, null, null);
        }

        /// <summary>For tests: lights outside of the view are drawn, too.</summary>
        internal bool DrawsHidden;
        /// <summary>For tests: how many lights of models were drawn the last time.</summary>
        internal int DrawnLights { get; private set; }

        public void RenderLights(DeviceContext context, Camera camera, List<RenderableLightInst> lights, float timeOfDay)
        {
            if (GBuffers == null) return;
            
            //instanced rendering of all other lights, using appropriate shapes
            //blend mode: additive


            var ps = (SampleCount > 1) ? LightMSPS : LightPS;

            context.VertexShader.Set(LightVS);
            context.PixelShader.Set(ps);

            LightVSVars.Vars.ViewProj = Matrix.Transpose(camera.ViewProjMatrix);
            LightVSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.LightHourMask = 0;
            LightVSVars.Vars.Pad1 = 0;
            LightVSVars.Update(context);
            LightVSVars.SetVSCBuffer(context, 0);

            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightPSVars.Vars.EnableShadows = 0;
            LightPSVars.Vars.RenderMode = 0;
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)SampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / SampleCount;
            LightPSVars.Update(context);
            LightPSVars.SetPSCBuffer(context, 0);

            context.PixelShader.SetShaderResources(0, GBuffers.DepthSRV);
            context.PixelShader.SetShaderResources(2, GBuffers.SRVs);
            context.PixelShader.SetSampler(0, SampleStateLinear);


            var planes = new ViewPlanes(camera.ViewProjMatrix);
            DrawnLights = 0;
            for (int i = 0; i < lights.Count; i++)
            {
                var li = lights[i];
                var rl = li.Light;
                if (!rl.IsActive(timeOfDay)) continue;

                var pos = rl.Position;
                var dir = rl.Direction;
                var tx = rl.TangentX;
                var ty = rl.TangentY;
                if (rl.Bone != null)
                {
                    var xform = rl.Bone.AnimTransform;
                    pos = xform.Multiply(pos);
                    dir = xform.MultiplyRot(dir);
                    tx = xform.MultiplyRot(tx);
                    ty = xform.MultiplyRot(ty);
                }

                LightInstVars.Vars.InstPosition = li.EntityPosition + li.EntityRotation.Multiply(pos) - camera.Position;
                LightInstVars.Vars.InstDirection = li.EntityRotation.Multiply(dir);
                LightInstVars.Vars.InstTangentX = li.EntityRotation.Multiply(tx);
                LightInstVars.Vars.InstTangentY = li.EntityRotation.Multiply(ty);
                LightInstVars.Vars.InstCapsuleExtent = li.EntityRotation.Multiply(rl.CapsuleExtent);
                LightInstVars.Vars.InstCullingPlaneNormal = li.EntityRotation.Multiply(rl.CullingPlaneNormal);
                LightInstVars.Vars.InstColour = rl.Colour;
                LightInstVars.Vars.InstIntensity = rl.Intensity;
                LightInstVars.Vars.InstFalloff = rl.Falloff;
                LightInstVars.Vars.InstFalloffExponent = rl.FalloffExponent;
                LightInstVars.Vars.InstConeInnerAngle = rl.ConeInnerAngle;
                LightInstVars.Vars.InstConeOuterAngle = rl.ConeOuterAngle;
                LightInstVars.Vars.InstType = (uint)rl.Type;
                LightInstVars.Vars.InstCullingPlaneOffset = rl.CullingPlaneOffset;
                LightInstVars.Vars.InstCullingPlaneEnable = ((rl.Flags & 0x40000) != 0) ? 1u : 0u;
                ref var vars = ref LightInstVars.Vars;
                if (!DrawsHidden && !planes.IsInView(new LightVolume(rl.Type, vars.InstPosition, vars.InstDirection, vars.InstTangentX, vars.InstTangentY, rl.Falloff,
                    (rl.Type == LightType.Capsule) ? vars.InstCapsuleExtent.X * 0.5f : rl.ConeOuterAngle)))
                {
                    continue;
                }
                var ptex = rl.RenderableProjectedTexture;
                bool useTexture = (ptex != null) && ptex.IsLoaded && (ptex.ShaderResourceView != null);
                LightInstVars.Vars.InstTextureEnable = useTexture ? 1u : 0u;
                if (useTexture) ptex!.SetPSResource(context, 7);
                LightInstVars.Update(context);
                LightInstVars.SetVSCBuffer(context, 1);
                LightInstVars.SetPSCBuffer(context, 2);
                DrawnLights++;

                switch (rl.Type)
                {
                    case LightType.Point:
                        LightSphere.Draw(context);
                        break;
                    case LightType.Spot:
                        LightCone.Draw(context);
                        break;
                    case LightType.Capsule:
                        LightCapsule.Draw(context);
                        break;
                    default:
                        break;
                }

            }


            context.VertexShader.Set(null);
            context.VertexShader.SetShaderResources(0, null, null, null);
            context.PixelShader.Set(null);
            context.PixelShader.SetShaderResources(0, null, null, null, null, null, null, null);
            context.PixelShader.SetSamplers(0, null, null);
        }


        public void SSAAPass(DeviceContext context)
        {
            if (SceneColour == null) return;
            
            //do antialiasing from SceneColour

            context.VertexShader.Set(FinalVS);
            context.PixelShader.Set(SSAAPS);

            context.PixelShader.SetShaderResources(0, SceneColour.SRV);
            context.PixelShader.SetSamplers(0, SampleStatePoint);

            SSAAPSVars.Vars.SampleCount = (uint)SSAASampleCount;
            SSAAPSVars.Vars.SampleMult = 1.0f / (SSAASampleCount * SSAASampleCount);
            SSAAPSVars.Vars.TexelSizeX = 1.0f / Width;
            SSAAPSVars.Vars.TexelSizeY = 1.0f / Height;
            SSAAPSVars.Update(context);
            SSAAPSVars.SetPSCBuffer(context, 0);

            context.InputAssembler.InputLayout = LightQuadLayout;
            LightQuad.Draw(context);

            context.VertexShader.Set(null);
            context.PixelShader.Set(null);
            context.PixelShader.SetShaderResources(0, null, null, null);
            context.PixelShader.SetSamplers(0, null, null);

        }


    }
}
