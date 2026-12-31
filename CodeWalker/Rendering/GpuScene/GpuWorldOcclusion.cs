using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using SharpDX.Direct3D;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering
{
    /// <param name="Camera">Of the scene, which may be moved by less than a pixel.</param>
    /// <param name="KeepsTerrain">Terrain is always drawn, because something half transparent may be drawn before what hides it.</param>
    internal readonly record struct OcclusionView(Camera Camera, Vector4 Wind, bool KeepsTerrain);

    // Leaves out what cannot be seen because something else is in front of it. What was visible in the last frame is drawn
    // first, but only its depth and into a target of its own. Everything is tested against that, and what is left is drawn as
    // if nothing had happened. The occluders are among that as well, so the depth buffer of the scene ends up at least as near.
    // An old list of what was visible only makes this less useful.
    internal sealed partial class GpuWorld
    {
        // for each vertex shader
        private const int MaximumOccluders = 4096;
        /// <summary>Part of the view that an occluder has to cover.</summary>
        private const float MinimumOccluder = 1 / 1000f;

        private readonly IndirectShader occluderShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldOccludersCS");
        private readonly IndirectShader depthShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldDepthCS");
        private readonly IndirectShader multisampledDepthShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldDepthMSCS");
        private readonly IndirectShader pyramidShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldPyramidCS");
        private readonly IndirectShader occlusionShader = GpuScene.Load(ShaderKind.Compute, "GpuWorldOcclusionCS");
        private readonly GpuShape[] occluderShapes = [GpuShape.All[(GpuMaterial.Basic, VertexType.Default)], GpuShape.All[(GpuMaterial.Terrain, VertexType.PNCCT)]];
        private readonly List<DepthLevelRow> depthLevels = [];

        private Texture2D? depthTexture;
        private DepthStencilView? depthTarget;
        private ShaderResourceView? depthView;
        private int depthSlot = -1;
        private Buffer? pyramid;
        private Buffer? seen;
        private Buffer? occluders;
        private Buffer? occluderCounts;

        /// <summary>For tests: hidden meshes are drawn as well.</summary>
        internal bool DrawsHidden;
        internal Texture2D? OcclusionDepth => depthTexture;
        internal Buffer? Pyramid => pyramid;
        /// <summary>The pyramid is that of this frame, and all that is in it will be drawn.</summary>
        internal bool HasPyramid;
        internal IReadOnlyList<DepthLevelRow> DepthLevels => depthLevels;

        private long OcclusionMemory => SizeOf(pyramid) + SizeOf(seen) + SizeOf(occluders) + SizeOf(occluderCounts)
            + (depthTexture is { } texture ? 4L * texture.Description.Width * texture.Description.Height * texture.Description.SampleDescription.Count : 0);

        /// <summary>Binds and clears the depth buffer for occluders, which is like the one that is bound now.</summary>
        /// <returns>False if nothing can be left out this time.</returns>
        private bool BeginOcclusion(DeviceContext context, in OcclusionView view)
        {
            if (DrawsHidden || context.OutputMerger.Depth is not { } scene)
            {
                return false;
            }
            var size = ((TextureCore)scene.Resource).Description;
            ref readonly var viewport = ref context.Rasterizer.Viewport;
            if (viewport.X != 0 || viewport.Y != 0 || viewport.Width != size.Width || viewport.Height != size.Height || viewport.MinDepth != 0 || viewport.MaxDepth != 1 || size.ArraySize != 1)
            {
                return false;
            }
            if (depthTexture == null || depthTexture.Description.Width != size.Width || depthTexture.Description.Height != size.Height
                || depthTexture.Description.SampleDescription.Count != scene.Samples.Count || depthTexture.Description.SampleDescription.Quality != scene.Samples.Quality)
            {
                CreateDepth(size.Width, size.Height, scene.Samples);
            }
            var finest = depthLevels[0];
            if (depthSlot < 0 || (long)Groups(finest.Width, 8) * Groups(finest.Height, 8) > D12.D3D12.ComputeShaderDispatchMaxThreadGroupsPerDimension)
            {
                return false;
            }
            shaders.SetOccluderTarget(context, depthTarget!);
            context.ClearDepthStencilView(depthTarget, DepthStencilClearFlags.Depth, 0, 0);
            return true;
        }

        private void CreateDepth(int width, int height, SampleDescription samples)
        {
            DisposeDepth();
            var multisampled = samples.Count > 1;
            depthTexture = new Texture2D(device, new Texture2DDescription
            {
                Width = width,
                Height = height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.R32_Typeless,
                SampleDescription = samples,
                BindFlags = BindFlags.DepthStencil | BindFlags.ShaderResource,
            });
            depthTarget = new DepthStencilView(device, depthTexture, new DepthStencilViewDescription
            {
                Format = Format.D32_Float,
                Dimension = multisampled ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D,
            });
            depthView = new ShaderResourceView(device, depthTexture, new ShaderResourceViewDescription
            {
                Format = Format.R32_Float,
                Dimension = multisampled ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
                Texture2D = { MipLevels = multisampled ? 0 : 1 },
            });
            depthSlot = device.ImmediateContext.Textures.Allocate(depthView);

            depthLevels.Clear();
            var level = new DepthLevelRow { Width = Groups(width, 4), Height = Groups(height, 4) };
            while (true)
            {
                depthLevels.Add(level);
                level.First += level.Width * level.Height;
                if (level.Width == 1 && level.Height == 1)
                {
                    break;
                }
                (level.Width, level.Height) = (Groups(level.Width, 2), Groups(level.Height, 2));
            }
            pyramid = GpuScene.CreateTable(device, level.First, sizeof(float));
        }

        internal ulong WriteLevels(DeviceContext context)
        {
            return Write<DepthLevelRow>(context, CollectionsMarshal.AsSpan(depthLevels));
        }

        /// <summary>Takes the hidden meshes out of the lists, before their keys are sorted.</summary>
        private void HideOccluded(DeviceContext context, in OcclusionView view)
        {
            var camera = view.Camera;
            Ensure(ref seen, nodes.Capacity, sizeof(uint));
            occluders ??= GpuScene.CreateTable(device, occluderShapes.Length * MaximumOccluders, IndirectCommands.MaterialDrawStride);
            occluderCounts ??= GpuScene.CreateTable(device, occluderShapes.Length, sizeof(uint));
            context.UpdateRanges(occluderCounts, stackalloc byte[2 * sizeof(uint)], [(0, 2 * sizeof(uint))]);

            var size = depthTexture!.Description;
            var row = new OcclusionRow
            {
                ViewProj = Matrix.Transpose(camera.ViewProjMatrix), // as in BasicShader.GetSceneVars
                CameraPosition = camera.Position,
                DepthMargin = camera.IsOrthographic || camera.IsMapView ? 1e-6f : 0,
                WindVector = view.Wind,
                ViewSize = new Vector2(size.Width, size.Height),
                LevelCount = depthLevels.Count,
                KeepsTerrain = view.KeepsTerrain || scene.TranslucentTerrain > 0 ? 1u : 0,
                Materials = frame.Materials,
                MaterialSize = frame.MaterialSize,
                MeshCount = frame.MeshCount,
                TotalPlace = framePages.Count,
                ListCount = lists.Count,
                NodeCount = nodes.Count,
                OccluderCapacity = MaximumOccluders,
                MinimumArea = size.Width * size.Height * MinimumOccluder,
            };
            compute.SetFrame(Write<OcclusionRow>(context, new ReadOnlySpan<OcclusionRow>(in row)));
            var levels = WriteLevels(context);
            var groups = Groups(itemCapacity, 64);
            compute.Run(occluderShader, groups, 0, 0, 0, [scene.Entities.Buffer, scene.EntityDraws.Buffer, scene.Meshes.Buffer, scene.MeshBounds.Buffer, items, keys, pageCounts, null, seen],
                [occluders, occluderCounts, results]);
            DrawOccluders(context, row, camera);

            context.RequireShaderRead(depthView!);
            compute.SetTextures();
            compute.SetResource(0, levels);
            for (var i = 0; i < depthLevels.Count; i++)
            {
                var tiles = Groups(depthLevels[i].Width, 8) * Groups(depthLevels[i].Height, 8);
                var shader = i > 0 ? pyramidShader : size.SampleDescription.Count > 1 ? multisampledDepthShader : depthShader;
                compute.Run(shader, tiles, (uint)i, (uint)size.SampleDescription.Count, (uint)depthSlot, [], [pyramid]);
            }

            compute.Run(occlusionShader, Groups(nodes.Count, 64), 0, 0, 0, [], [null, null, null, null, seen]);
            compute.SetResource(7, levels);
            compute.Run(occlusionShader, groups, 1, 0, 0, [scene.Entities.Buffer, null, scene.Meshes.Buffer, scene.MeshBounds.Buffer, items, pyramid, pageCounts],
                [keys, listCounts, listStarts, results, seen]);
        }

        // With the same vertex shaders, constants and states as in GpuScene.BeginPass, so that they end up in the same place.
        private void DrawOccluders(DeviceContext context, in OcclusionRow row, Camera camera)
        {
            var list = compute.List;
            var viewAddress = Write<BasicShaderVSSceneVars>(context, [new BasicShaderVSSceneVars { ViewProj = row.ViewProj, WindVector = row.WindVector }]);
            var passAddress = Write<PassRow>(context, [new PassRow { CameraPosition = camera.Position, Timer = shaders.Trees.WindTimer }]);
            context.AllocateConstants(GpuScene.MaximumConstants, out var shadowAddress).Clear(); // the shadow map comes later, and is only for colours
            context.RequireState(scene.Entities.Buffer, StateTracker.ShaderRead);
            context.RequireState(scene.MaterialConstants.Buffer, D12.ResourceStates.VertexAndConstantBuffer);
            context.RequireState(occluders!, D12.ResourceStates.IndirectArgument);
            context.RequireState(occluderCounts!, D12.ResourceStates.IndirectArgument);
            context.SetAllTargets();
            list.SetGraphicsRootSignature(device.Indirect.MaterialRoot);
            list.SetGraphicsRootConstantBufferView(IndirectCommands.VertexScene, viewAddress);
            list.SetGraphicsRootConstantBufferView(IndirectCommands.PixelScene, viewAddress); // read by nobody
            list.SetGraphicsRootConstantBufferView(IndirectCommands.ShadowConstants, shadowAddress);
            list.SetGraphicsRootConstantBufferView(IndirectCommands.PassConstants, passAddress);
            list.SetGraphicsRootShaderResourceView(IndirectCommands.EntityTable, scene.Entities.Buffer.BufferCore.Address);
            list.SetGraphicsRootDescriptorTable(IndirectCommands.MaterialTextures, context.TextureTable);
            list.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
            for (var i = 0; i < occluderShapes.Length; i++)
            {
                list.SetPipelineState(context.GetMaterialPipeline(occluderShapes[i].VertexShader, null, scene.VertexLayout));
                list.ExecuteIndirect(device.Indirect.MaterialDraws, MaximumOccluders, occluders!.BufferCore.Native!, (ulong)(i * MaximumOccluders) * IndirectCommands.MaterialDrawStride,
                    occluderCounts!.BufferCore.Native!, (ulong)i * sizeof(uint));
            }
        }

        private void DisposeDepth()
        {
            if (depthSlot >= 0)
            {
                device.ImmediateContext.Textures.Free(depthSlot);
                depthSlot = -1;
            }
            depthView?.Dispose();
            depthTarget?.Dispose();
            depthTexture?.Dispose();
            pyramid?.Dispose();
            (depthView, depthTarget, depthTexture, pyramid) = (null, null, null, null);
        }

        private void DisposeOcclusion()
        {
            DisposeDepth();
            seen?.Dispose();
            occluders?.Dispose();
            occluderCounts?.Dispose();
        }
    }
}
