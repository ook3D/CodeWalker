using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;
using SharpDX;
using CodeWalker.GameFiles;
using CodeWalker.World;

namespace CodeWalker.Rendering
{

    public struct TreesLodShaderVSSceneVars
    {
        public Matrix ViewProj;
    }
    public struct TreesLodShaderVSEntityVars
    {
        public Vector4 CamRel;
        public Quaternion Orientation;
        public uint HasSkeleton;
        public uint HasTransforms;
        public uint Pad0;
        public uint Pad1;
        public Vector3 Scale;
        public uint Pad2;
    }
    public struct TreesLodShaderVSModelVars
    {
        public Matrix Transform;
    }
    public struct TreesLodShaderVSGeometryVars
    {
        public Vector4 AlphaTest;
        public Vector4 AlphaScale;
        public Vector4 UseTreeNormals;
        public Vector4 treeLod2Normal;
        public Vector4 treeLod2Params;
    }
    public struct TreesLodShaderVSWindVars
    {
        public Vector4 WindVector;       // XY = wind amplitude, ZW = wind phase
        public Vector4 umGlobalParams;   // material: X=scaleH, Y=scaleV, Z=stiffnessMultiplier
        public Vector4 WindGlobalParams; // material: X=windScale (GTA5: collision radii, .x free for wind scale)
        public float GlobalTimer;        // accumulated wind timer
        public float WindPad0;
        public float WindPad1;
        public float WindPad2;
    }
    public struct TreesLodShaderPSSceneVars
    {
        public ShaderGlobalLightParams GlobalLights;
    }
    public struct TreesLodShaderPSEntityVars
    {
        public uint EnableTexture;
        public uint Pad1;
        public uint Pad2;
        public uint Pad3;
    }

    public class TreesLodShader : Shader, IDisposable
    {
        bool disposed = false;

        VertexShader vs;
        PixelShader ps;
        PixelShader psdef;
        GpuVarsBuffer<TreesLodShaderVSSceneVars> VSSceneVars;
        GpuVarsBuffer<TreesLodShaderVSEntityVars> VSEntityVars;
        GpuVarsBuffer<TreesLodShaderVSModelVars> VSModelVars;
        GpuVarsBuffer<TreesLodShaderVSGeometryVars> VSGeomVars;
        GpuVarsBuffer<TreesLodShaderVSWindVars> VSWindVars;
        GpuVarsBuffer<TreesLodShaderPSSceneVars> PSSceneVars;
        GpuVarsBuffer<TreesLodShaderPSEntityVars> PSEntityVars;
        SamplerState? texsampler;

        private Dictionary<VertexType, InputLayout> layouts = new Dictionary<VertexType, InputLayout>();

        public bool Deferred = false;
        public Vector4 WindVector = Vector4.Zero;
        public float WindTimer = 0.0f;


        public TreesLodShader(Device device)
        {
            byte[] vsbytes = PathUtil.ReadAllBytes("Shaders\\TreesLodVS.cso");
            byte[] psbytes = PathUtil.ReadAllBytes("Shaders\\TreesLodPS.cso");
            byte[] psdefbytes = PathUtil.ReadAllBytes("Shaders\\TreesLodPS_Deferred.cso");

            vs = new VertexShader(device, vsbytes);
            ps = new PixelShader(device, psbytes);
            psdef = new PixelShader(device, psdefbytes);

            VSSceneVars = new GpuVarsBuffer<TreesLodShaderVSSceneVars>(device);
            VSEntityVars = new GpuVarsBuffer<TreesLodShaderVSEntityVars>(device);
            VSModelVars = new GpuVarsBuffer<TreesLodShaderVSModelVars>(device);
            VSGeomVars = new GpuVarsBuffer<TreesLodShaderVSGeometryVars>(device);
            VSWindVars = new GpuVarsBuffer<TreesLodShaderVSWindVars>(device);
            PSSceneVars = new GpuVarsBuffer<TreesLodShaderPSSceneVars>(device);
            PSEntityVars = new GpuVarsBuffer<TreesLodShaderPSEntityVars>(device);

            //layouts.Add(VertexType.PNCCT, new InputLayout(device, vsbytes, VertexTypePNCCT.GetLayout()));
            layouts.Add(VertexType.PNCCTTTT, new InputLayout(device, vsbytes, VertexTypeGTAV.GetLayout(VertexType.PNCCTTTT)));



            texsampler = new SamplerState(device, new SamplerStateDescription()
            {
                AddressU = TextureAddressMode.Wrap,
                AddressV = TextureAddressMode.Wrap,
                AddressW = TextureAddressMode.Wrap,
                BorderColor = Color.Black,
                ComparisonFunction = Comparison.Always,
                Filter = Filter.MinMagMipLinear,
                MaximumAnisotropy = 1,
                MaximumLod = float.MaxValue,
                MinimumLod = 0,
                MipLodBias = 0,
            });

        }



        public override void SetShader(DeviceContext context)
        {
            context.VertexShader.Set(vs);
            context.PixelShader.Set(Deferred ? psdef : ps);
        }

        public override bool SetInputLayout(DeviceContext context, VertexType type)
        {
            InputLayout? l;
            if (layouts.TryGetValue(type, out l))
            {
                context.InputAssembler.InputLayout = l;
                return true;
            }
            return false;
        }

        internal SamplerState PixelSampler => SceneSampler(texsampler!);

        public override void SetSceneVars(DeviceContext context, Camera camera, Shadowmap? shadowmap, ShaderGlobalLights lights)
        {
            VSSceneVars.Vars.ViewProj = Matrix.Transpose(camera.ViewProjMatrix);
            VSSceneVars.Update(context);
            VSSceneVars.SetVSCBuffer(context, 0);

            PSSceneVars.Vars.GlobalLights = lights.Params;
            PSSceneVars.Update(context);
            PSSceneVars.SetPSCBuffer(context, 0);

            // Wind parameters - WindVector and GlobalTimer are set per-frame by ShaderManager
            VSWindVars.Vars.WindVector = WindVector;
            VSWindVars.Vars.GlobalTimer = WindTimer;
            // umGlobalParams is set per-geometry in SetGeomVars
            VSWindVars.Update(context);
            VSWindVars.SetVSCBuffer(context, 4);
        }

        public override void SetEntityVars(DeviceContext context, ref RenderableInst rend)
        {
            VSEntityVars.Vars.CamRel = new Vector4(rend.CamRel, 0.0f);
            VSEntityVars.Vars.Orientation = rend.Orientation;
            VSEntityVars.Vars.Scale = rend.Scale;
            VSEntityVars.Vars.HasSkeleton = rend.Renderable.HasSkeleton ? 1u : 0;
            VSEntityVars.Vars.HasTransforms = rend.Renderable.HasTransforms ? 1u : 0;
            VSEntityVars.Update(context);
            VSEntityVars.SetVSCBuffer(context, 1);
        }

        public override void SetModelVars(DeviceContext context, RenderableModel model)
        {
            if (!model.UseTransform) return;
            VSModelVars.Vars.Transform = Matrix.Transpose(model.Transform);
            VSModelVars.Update(context);
            VSModelVars.SetVSCBuffer(context, 2);
        }

        public override void SetGeomVars(DeviceContext context, RenderableGeometry geom)
        {
            GeometryTextures textures = default;
            GetGeomVars(geom, ref PSEntityVars.Vars, ref VSGeomVars.Vars, ref VSWindVars.Vars, ref textures);

            VSGeomVars.Update(context);
            VSGeomVars.SetVSCBuffer(context, 3);

            // Update wind vars with per-geometry umGlobalParams
            VSWindVars.Vars.WindVector = WindVector;
            VSWindVars.Vars.GlobalTimer = WindTimer;
            VSWindVars.Update(context);
            VSWindVars.SetVSCBuffer(context, 4);

            PSEntityVars.Update(context);
            PSEntityVars.SetPSCBuffer(context, 1);

            if (textures[0] != null)
            {
                context.PixelShader.SetSampler(0, PixelSampler);
            }
            textures.Bind(context);
        }

        /// <summary>Everything about a geometry. The rest of the wind is the frame's.</summary>
        internal static void GetGeomVars(RenderableGeometry geom, ref TreesLodShaderPSEntityVars psVars, ref TreesLodShaderVSGeometryVars vsVars,
            ref TreesLodShaderVSWindVars windVars, ref GeometryTextures textures)
        {
            RenderableTexture? texture = null; // ((geom.Textures != null) && (geom.Textures.Length > 0)) ? geom.Textures[0] : null;

            //trees_lod2
            //PNCCTTTT: texcoord2 seems to be 0-1 for the billboard, vertex pos is billboard root.
            //param for billboard dir... (treeLod2Normal)

            //trees_lod
            //PNCCT:


            if (geom.VertexType != VertexType.PNCCTTTT)
            { }

            var shader = geom.DrawableGeom?.Shader;
            if (shader?.Name.Hash == 1874959840)
            {

                var hashes = shader.EntriesBlock?.NameHashes ?? [];
                var sparams = shader.EntriesBlock?.Entries ?? [];
                int nparams = Math.Min(hashes.Length, sparams.Length);

                // Start with values parsed from material during Renderable init
                // (these are properly populated from the material's umGlobalParams/WindGlobalParams)
                windVars.umGlobalParams = geom.UmGlobalParams;
                windVars.WindGlobalParams = geom.WindGlobalParams;

                //not every material has all of these, and the last one's values are still here
                vsVars.AlphaTest = Vector4.Zero;
                vsVars.AlphaScale = Vector4.Zero;
                vsVars.UseTreeNormals = Vector4.Zero;
                vsVars.treeLod2Normal = Vector4.Zero;
                vsVars.treeLod2Params = Vector4.Zero;

                for (int i = 0; i < nparams; i++)
                {
                    var h = (ShaderParamNames)hashes[i];
                    if (sparams[i]?.Data is not Vector4 value) continue;
                    switch (h)
                    {
                        case ShaderParamNames.AlphaTest: vsVars.AlphaTest = value; break;
                        case ShaderParamNames.AlphaScale: vsVars.AlphaScale = value; break;
                        case ShaderParamNames.UseTreeNormals: vsVars.UseTreeNormals = value; break;
                        case ShaderParamNames.treeLod2Normal: vsVars.treeLod2Normal = value; break;
                        case ShaderParamNames.treeLod2Params: vsVars.treeLod2Params = value; break;
                        case ShaderParamNames.umGlobalParams: windVars.umGlobalParams = value; break;
                        case ShaderParamNames.WindGlobalParams: windVars.WindGlobalParams = value; break;
                    }
                }


            }
            else
            {
                vsVars.AlphaTest = Vector4.Zero;
                vsVars.AlphaScale = Vector4.Zero;
                vsVars.UseTreeNormals = Vector4.Zero;
                vsVars.treeLod2Normal = Vector4.Zero;
                vsVars.treeLod2Params = Vector4.Zero;
                windVars.umGlobalParams = geom.UmGlobalParams;
                windVars.WindGlobalParams = geom.WindGlobalParams;
            }

            if ((geom.RenderableTextures != null) && (geom.RenderableTextures.Length > 0))
            {
                for (int i = 0; i < geom.RenderableTextures.Length; i++)
                {
                    var itex = geom.RenderableTextures[i];
                    var ihash = geom.TextureParamHashes[i];
                    switch (ihash)
                    {
                        case ShaderParamNames.DiffuseSampler:
                            texture = itex;
                            break;
                    }
                    if (texture != null) break;
                }

                ////try get default diffuse texture
                //if ((geom.DiffuseSampler >= 0) && (geom.DiffuseSampler < geom.Textures.Length))
                //{
                //    texture = geom.Textures[geom.DiffuseSampler];
                //}
                //if ((texture == null) && (geom.TextureSampler_layer0 >= 0) && (geom.TextureSampler_layer0 < geom.Textures.Length))
                //{
                //    texture = geom.Textures[geom.TextureSampler_layer0];
                //}
                //if ((texture == null) && (geom.TextureSampler_layer1 >= 0) && (geom.TextureSampler_layer1 < geom.Textures.Length))
                //{
                //    texture = geom.Textures[geom.TextureSampler_layer1];
                //}
                //if ((texture == null) && (geom.TextureSampler_layer2 >= 0) && (geom.TextureSampler_layer2 < geom.Textures.Length))
                //{
                //    texture = geom.Textures[geom.TextureSampler_layer2];
                //}
                //if ((texture == null) && (geom.TextureSampler_layer3 >= 0) && (geom.TextureSampler_layer3 < geom.Textures.Length))
                //{
                //    texture = geom.Textures[geom.TextureSampler_layer3];
                //}

                //fallback try get first texture...
                int index = 0;
                while (((texture == null) || (texture.Texture2D == null)) && (index < geom.RenderableTextures.Length))
                {
                    texture = geom.RenderableTextures[index];
                    index++;
                }
            }


            bool usediff = ((texture != null) && (texture.Texture2D != null) && (texture.ShaderResourceView != null));
            psVars.EnableTexture = usediff ? 1u : 0u;
            textures[0] = usediff ? texture!.ShaderResourceView : null;
        }

        public override void UnbindResources(DeviceContext context)
        {
            context.VertexShader.SetConstantBuffer(0, null);
            context.PixelShader.SetConstantBuffer(0, null);
            context.VertexShader.SetConstantBuffer(1, null);
            context.VertexShader.SetConstantBuffer(2, null);
            context.VertexShader.SetConstantBuffer(3, null);
            context.VertexShader.SetConstantBuffer(4, null);
            context.PixelShader.SetConstantBuffer(1, null);
            context.PixelShader.SetSampler(0, null);
            context.PixelShader.SetShaderResource(0, null);
            context.VertexShader.Set(null);
            context.PixelShader.Set(null);
        }

        public void Dispose()
        {
            if (disposed) return;

            if (texsampler != null)
            {
                texsampler.Dispose();
                texsampler = null;
            }

            foreach (InputLayout layout in layouts.Values)
            {
                layout.Dispose();
            }
            layouts.Clear();

            VSSceneVars.Dispose();
            VSEntityVars.Dispose();
            VSModelVars.Dispose();
            VSGeomVars.Dispose();
            VSWindVars.Dispose();
            PSSceneVars.Dispose();
            PSEntityVars.Dispose();

            psdef.Dispose();
            ps.Dispose();
            vs.Dispose();

            disposed = true;
        }
    }
}
