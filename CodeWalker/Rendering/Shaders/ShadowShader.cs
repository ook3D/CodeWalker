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

    public struct ShadowShaderVSSceneVars
    {
        public Matrix ViewProj;
        public Vector4 WindVector;
    }
    public struct ShadowShaderVSEntityVars
    {
        public Vector4 CamRel;
        public Quaternion Orientation;
        public uint HasSkeleton;
        public uint HasTransforms;
        public uint TintPaletteIndex;
        public uint Pad1;
        public Vector3 Scale;
        public uint Pad2;
    }
    public struct ShadowShaderVSModelVars
    {
        public Matrix Transform;
    }
    //public struct ShadowShaderVSGeomVars
    //{
    //    public uint EnableTint;
    //    public float TintYVal;
    //    public uint IsDecal;
    //    public uint Pad5;
    //}
    public struct ShadowShaderGeomVars
    {
        public uint EnableTexture;
        public uint EnableTint;
        public uint IsDecal;
        public uint EnableWind;
        public Vector4 WindOverrideParams;
        public Vector4 AlphaParams;
    }

    public class ShadowShader : Shader, IDisposable
    {
        bool disposed = false;

        VertexShader shadowvs;
        VertexShader shadowvs_skin;
        PixelShader shadowps;

        GpuVarsBuffer<ShadowShaderVSSceneVars> VSSceneVars;
        GpuVarsBuffer<ShadowShaderVSEntityVars> VSEntityVars;
        GpuVarsBuffer<ShadowShaderVSModelVars> VSModelVars;
        GpuVarsBuffer<ShadowShaderGeomVars> GeomVars;
        GpuABuffer<Matrix3_s> BoneMatrices;
        GpuABuffer<Vector4> ClothVertices;

        SamplerState? texsampler;
        SamplerState? texsamplerc;
        //public bool DecalMode = false;

        public Vector4 WindVector { get; set; }

        Matrix3_s[] defaultBoneMatrices;
        bool defaultBoneMatricesBound = false;
        bool geometryBonesBound = false;
        RenderableModel? boneModel; //the bones to go back to after a geometry with its own


        private Dictionary<VertexType, InputLayout> layouts = new Dictionary<VertexType, InputLayout>();

        /// <summary>Vertices without bones, which ShadowVS and GpuShadowVS read.</summary>
        internal static readonly (VertexType Type, VertexDeclarationTypes Fields)[] StaticLayouts =
        [
            (VertexType.Default, VertexDeclarationTypes.GTAV1),
            (VertexType.DefaultEx, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCT, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTTTT, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTTX_2, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTTX_3, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTTTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTTX_2, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTTTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTT, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCCTX, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCH2, VertexDeclarationTypes.GTAV3),
            (VertexType.PCCH2H4, VertexDeclarationTypes.GTAV2),
            (VertexType.PNCTT, VertexDeclarationTypes.GTAV1),
            (VertexType.PNCTTT, VertexDeclarationTypes.GTAV1),
        ];

        public ShadowShader(Device device)
        {
            byte[] vsbytes = PathUtil.ReadAllBytes("Shaders\\ShadowVS.cso");
            byte[] vssbytes = PathUtil.ReadAllBytes("Shaders\\ShadowVS_Skin.cso");
            byte[] psbytes = PathUtil.ReadAllBytes("Shaders\\ShadowPS.cso");

            shadowvs = new VertexShader(device, vsbytes);
            shadowvs_skin = new VertexShader(device, vssbytes);
            shadowps = new PixelShader(device, psbytes);


            VSSceneVars = new GpuVarsBuffer<ShadowShaderVSSceneVars>(device);
            VSEntityVars = new GpuVarsBuffer<ShadowShaderVSEntityVars>(device);
            VSModelVars = new GpuVarsBuffer<ShadowShaderVSModelVars>(device);
            GeomVars = new GpuVarsBuffer<ShadowShaderGeomVars>(device);
            BoneMatrices = new GpuABuffer<Matrix3_s>(device, 255);
            ClothVertices = new GpuABuffer<Vector4>(device, 254);


            //supported layouts - requires Position, Normal, Colour, Texcoord
            foreach (var (type, fields) in StaticLayouts)
            {
                layouts.Add(type, new InputLayout(device, vsbytes, VertexTypeGTAV.GetLayout(type, fields)));
            }

            layouts.Add(VertexType.PBBNCT, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCT)));
            layouts.Add(VertexType.PBBNCTX, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCTX)));
            layouts.Add(VertexType.PBBNCTT, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCTT)));
            layouts.Add(VertexType.PBBNCTTT, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCTTT)));
            layouts.Add(VertexType.PBBNCCT, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCCT)));
            layouts.Add(VertexType.PBBNCCTT, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCCTT)));//TODO
            layouts.Add(VertexType.PBBNCCTX, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCCTX)));
            layouts.Add(VertexType.PBBNCTTX, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCTTX)));
            layouts.Add(VertexType.PBBNCTTTX, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCTTTX)));//TODO
            layouts.Add(VertexType.PBBNCCTTX, new InputLayout(device, vssbytes, VertexTypeGTAV.GetLayout(VertexType.PBBNCCTTX)));//TODO
            //PBBCCT todo
            //PBBNC todo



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
            texsamplerc = new SamplerState(device, new SamplerStateDescription()
            {
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                BorderColor = Color.Black,
                ComparisonFunction = Comparison.Always,
                Filter = Filter.MinMagMipPoint,
                MaximumAnisotropy = 1,
                MaximumLod = float.MaxValue,
                MinimumLod = 0,
                MipLodBias = 0,
            });



            defaultBoneMatrices = new Matrix3_s[255];
            for (int i = 0; i < 255; i++)
            {
                defaultBoneMatrices[i].Row1 = Vector4.UnitX;
                defaultBoneMatrices[i].Row2 = Vector4.UnitY;
                defaultBoneMatrices[i].Row3 = Vector4.UnitZ;
            }

        }



        public override void SetShader(DeviceContext context)
        {
            context.PixelShader.Set(shadowps);
        }

        public override bool SetInputLayout(DeviceContext context, VertexType type)
        {
            InputLayout? l;
            if (layouts.TryGetValue(type, out l))
            {
                VertexShader vs = shadowvs;
                switch (type)
                {
                    case VertexType.PBBNCT:
                    case VertexType.PBBNCTX:
                    case VertexType.PBBNCTT:
                    case VertexType.PBBNCTTT:
                    case VertexType.PBBNCCT:
                    case VertexType.PBBNCCTT:
                    case VertexType.PBBNCCTX:
                    case VertexType.PBBNCTTX:
                    case VertexType.PBBNCTTTX:
                    case VertexType.PBBNCCTTX:
                        vs = shadowvs_skin;
                        break;
                }

                context.VertexShader.Set(vs);


                context.InputAssembler.InputLayout = l;
                return true;
            }
            return false;
        }

        public override void SetSceneVars(DeviceContext context, Camera camera, Shadowmap? shadowmap, ShaderGlobalLights lights)
        {
        }
        /// <summary>What the vertex shader reads for a cascade.</summary>
        internal static ShadowShaderVSSceneVars GetSceneVars(Matrix shadowviewproj, Vector4 wind)
        {
            return new ShadowShaderVSSceneVars { ViewProj = Matrix.Transpose(shadowviewproj), WindVector = wind };
        }
        /// <param name="source">Where the GPU has written them, or zero. Has to be taken back with <see cref="ResetSceneVars"/>.</param>
        public void SetSceneVars(DeviceContext context, Matrix shadowviewproj, ulong source = 0)
        {
            VSSceneVars.Vars = GetSceneVars(shadowviewproj, WindVector);
            VSSceneVars.Update(context);
            context.SetConstantsSource(VSSceneVars.Buffer!, source);
            VSSceneVars.SetVSCBuffer(context, 0);

            //same for every geometry
            VSEntityVars.SetVSCBuffer(context, 1);
            GeomVars.SetPSCBuffer(context, 0);
            GeomVars.SetVSCBuffer(context, 3);
            context.VertexShader.SetSampler(0, texsamplerc);
            context.PixelShader.SetSampler(0, texsampler);
        }

        public void ResetSceneVars(DeviceContext context)
        {
            context.SetConstantsSource(VSSceneVars.Buffer!, 0);
        }

        public override void SetEntityVars(DeviceContext context, ref RenderableInst rend)
        {
            VSEntityVars.Vars.CamRel = new Vector4(rend.CamRel, 0.0f);
            VSEntityVars.Vars.Orientation = rend.Orientation;
            VSEntityVars.Vars.Scale = rend.Scale;
            VSEntityVars.Vars.HasSkeleton = rend.Renderable.HasSkeleton ? 1u : 0;
            VSEntityVars.Vars.HasTransforms = rend.Renderable.HasTransforms ? 1u : 0;
            VSEntityVars.Vars.TintPaletteIndex = rend.TintPaletteIndex;
            VSEntityVars.Update(context);
        }

        public override void SetModelVars(DeviceContext context, RenderableModel model)
        {
            boneModel = model;
            SetModelBones(context, model);
            if (model.Owner?.Cloth?.Vertices != null)
            {
                SetClothVertices(context, model.Owner.Cloth.Vertices);
            }
            else
            {
                context.VertexShader.SetConstantBuffer(8, null); //not the last model's cloth
            }

            if (!model.UseTransform) return;
            VSModelVars.Vars.Transform = Matrix.Transpose(model.Transform);
            VSModelVars.Update(context);
            VSModelVars.SetVSCBuffer(context, 2);
        }

        public override void SetGeomVars(DeviceContext context, RenderableGeometry geom)
        {
            var texture = GetTexture(geom);
            GeomVars.Vars = GetGeomVars(geom, texture);
            GeomVars.Update(context);

            if (texture?.ShaderResourceView != null)
            {
                texture.SetPSResource(context, 0);
            }


            if (geom.BoneTransforms is { Length: > 0 })
            {
                SetBoneMatrices(context, geom.BoneTransforms);
                defaultBoneMatricesBound = false;
                geometryBonesBound = true;
            }
            else if (geometryBonesBound) //by the geometry before this one
            {
                SetModelBones(context, boneModel);
            }

        }

        /// <summary>The texture whose alpha decides what casts a shadow. It may not be loaded.</summary>
        internal static RenderableTexture? GetTexture(RenderableGeometry geom)
        {
            RenderableTexture? texture = null; // ((geom.Textures != null) && (geom.Textures.Length > 0)) ? geom.Textures[0] : null;
            //RenderableTexture tintpal = null;

            //float tntpalind = 0.0f;

            if ((geom.RenderableTextures != null) && (geom.RenderableTextures.Length > 0))
            {
                for (int i = 0; i < geom.RenderableTextures.Length; i++)
                {
                    var itex = geom.RenderableTextures[i];
                    if (geom.HDTextureEnable)
                    {
                        var hdtex = geom.RenderableTexturesHD[i];
                        if (hdtex?.IsLoaded == true) itex = hdtex;
                    }
                    var ihash = geom.TextureParamHashes[i];
                    switch (ihash)
                    {
                        case ShaderParamNames.DiffuseSampler:
                        case ShaderParamNames.TextureSampler_layer0:
                        case ShaderParamNames.TextureSampler_layer1:
                        case ShaderParamNames.TextureSampler_layer2:
                        case ShaderParamNames.TextureSampler_layer3:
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

                //fallback try get first texture... eventaully remove this! (helps with water for now)
                int index = 0;
                while (((texture == null)) && (index < geom.RenderableTextures.Length))
                {
                    texture = geom.RenderableTextures[index];
                    index++;
                }


                //if ((geom.PaletteTexture >= 0) && (geom.PaletteTexture < geom.Textures.Length))
                //{
                //    tintpal = geom.Textures[geom.PaletteTexture];
                //    if (tintpal.Texture != null)
                //    {
                //        //this is slightly dodgy but vsentvarsdata should have the correct value in it...
                //        tntpalind = (vsentvarsdata.TintPaletteIndex + 0.5f) / tintpal.Texture.Height;
                //    }
                //}
            }

            return texture;
        }

        internal static ShadowShaderGeomVars GetGeomVars(RenderableGeometry geom, RenderableTexture? texture)
        {
            uint windflag = 0;
            uint tintflag = 0;
            var shaderFile = geom.DrawableGeom?.Shader?.FileName ?? 0;
            switch (shaderFile.Hash)
            {
                case 2245870123: //trees_normal_diffspec_tnt.sps
                case 3334613197: //trees_tnt.sps
                case 1229591973://{trees_normal_spec_tnt.sps}
                case 2322653400://{trees.sps}
                case 3192134330://{trees_normal.sps}
                case 1224713457://{trees_normal_spec.sps}
                case 4265705004://{trees_normal_diffspec.sps}
                    windflag = 1;
                    break;
                case 231364109: //weapon_normal_spec_cutout_palette.sps
                case 3294641629://weapon_normal_spec_detail_palette.sps
                case 731050667: //weapon_normal_spec_palette.sps
                    tintflag = 2; //use diffuse sampler alpha for tint lookup! (ignore texture alpha in PS)
                    break;
            }

            return new ShadowShaderGeomVars
            {
                EnableTexture = (texture?.ShaderResourceView != null) ? 1u : 0u,
                EnableTint = tintflag,// usetint ? 1u : 0u;
                IsDecal = 0u,// DecalMode ? 1u : 0u;
                EnableWind = windflag,
                AlphaParams = new Vector4(
                    MaterialAlpha.Mode(shaderFile.Hash, (geom.DrawableGeom?.Shader?.RenderBucket ?? 0)), geom.HardAlphaBlend,
                    geom.TreeAlphaScale, geom.TreeAlphaTest),
                WindOverrideParams = geom.WindOverrideParams,
            };
        }

        private void SetModelBones(DeviceContext context, RenderableModel? model)
        {
            geometryBonesBound = false;
            if (model?.Owner?.Skeleton?.BoneTransforms is { Length: > 0 } bones)
            {
                SetBoneMatrices(context, bones);
                defaultBoneMatricesBound = false;
            }
            else if (!defaultBoneMatricesBound)
            {
                SetBoneMatrices(context, defaultBoneMatrices);
                defaultBoneMatricesBound = true;
            }
            else
            {
                BoneMatrices.SetVSCBuffer(context, 7); //another shader may have bound its own
            }
        }

        public void SetBoneMatrices(DeviceContext context, Matrix3_s[] matrices)
        {
            BoneMatrices.Update(context, matrices);
            BoneMatrices.SetVSCBuffer(context, 7);
        }

        public void SetClothVertices(DeviceContext context, Vector4[] vertices)
        {
            ClothVertices.Update(context, vertices);
            ClothVertices.SetVSCBuffer(context, 8);
        }


        public override void UnbindResources(DeviceContext context)
        {
            context.VertexShader.SetConstantBuffer(0, null);
            context.VertexShader.SetConstantBuffer(1, null);
            context.VertexShader.SetConstantBuffer(2, null);
            context.VertexShader.SetConstantBuffer(3, null);
            context.PixelShader.SetConstantBuffer(0, null);
            context.VertexShader.SetSampler(0, null);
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
            if (texsamplerc != null)
            {
                texsamplerc.Dispose();
                texsamplerc = null;
            }

            foreach (InputLayout layout in layouts.Values)
            {
                layout.Dispose();
            }
            layouts.Clear();

            VSSceneVars.Dispose();
            VSEntityVars.Dispose();
            VSModelVars.Dispose();
            GeomVars.Dispose();
            BoneMatrices.Dispose();
            ClothVertices.Dispose();


            shadowps.Dispose();
            shadowvs.Dispose();
            shadowvs_skin.Dispose();

            disposed = true;
        }
    }
}
