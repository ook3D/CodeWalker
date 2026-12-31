using CodeWalker.GameFiles;
using SharpDX;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using MapFlags = CodeWalker.Rendering.Direct3D12.MapFlags;
using CodeWalker.World;

namespace CodeWalker.Rendering
{
    public abstract class Shader
    {
        public MipBiasSamplers? MipBias; //set while the scene is being upscaled

        protected SamplerState SceneSampler(SamplerState sampler) => MipBias?.Get(sampler) ?? sampler;

        public abstract void SetShader(DeviceContext context);
        public abstract bool SetInputLayout(DeviceContext context, VertexType type);
        public abstract void SetSceneVars(DeviceContext context, Camera camera, Shadowmap? shadowmap, ShaderGlobalLights lights);
        public abstract void SetEntityVars(DeviceContext context, ref RenderableInst rend);
        public abstract void SetModelVars(DeviceContext context, RenderableModel model);
        public abstract void SetGeomVars(DeviceContext context, RenderableGeometry geom);
        public abstract void UnbindResources(DeviceContext context);

        //public abstract void Dispose();

    }
}
