using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using CodeWalker.World;
using SharpDX;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering
{
    internal enum CullStep
    {
        Mark,
        Write,
        Grass,
        LodLights,
    }

    /// <summary>
    /// Lets the GPU leave out grass and LOD lights that cannot be seen. What is left stays in its order, because grass covers
    /// other grass and the sum of lights depends on it. Each batch of grass and each buffer of lights is a job of its own,
    /// with a place for all that it may draw.
    /// </summary>
    internal sealed class GpuCuller : IDisposable
    {
        // of the shaders
        public const int GroupSize = 64;
        private const int LightSize = 80;
        /// <summary>One less than what can be summed up.</summary>
        public const int MaximumGroups = GpuSorter.MaximumValues - 1;

        private readonly Device device;
        private readonly GpuCompute compute;
        private readonly GpuSorter sorter;
        private readonly IndirectShader grassShader = GpuScene.Load(ShaderKind.Compute, "GpuCullGrassCS");
        private readonly IndirectShader lightShader = GpuScene.Load(ShaderKind.Compute, "GpuCullLightsCS");
        private readonly IndirectShader listShader = GpuScene.Load(ShaderKind.Compute, "GpuCullListCS");
        private readonly IndirectShader copyShader = GpuScene.Load(ShaderKind.Compute, "GpuCullCopyCS");
        private readonly IndirectShader drawShader = GpuScene.Load(ShaderKind.Compute, "GpuCullDrawsCS");
        private readonly Dictionary<VertexType, VertexShader> grassShaders = [];
        private readonly List<VertexShader> vertexShaders = [];

        private Buffer? groups;
        private Buffer? starts;
        private Buffer? list;
        private ShaderResourceView? listView;
        private Buffer? arguments;
        // the lights that are drawn. Each buffer of them has a place, which starts at a group, and a view from there on
        private Buffer? seenLights;
        private readonly Dictionary<int, ShaderResourceView> lightViews = [];

        // of the frame
        private readonly List<JobRow> jobs = [];
        private readonly List<DrawRow> draws = [];
        private readonly List<GpuSBuffer<rage__fwGrassInstanceListDef__InstanceData>> grassSources = [];
        private readonly List<RenderableLODLights.Group> lightSources = [];
        private readonly List<(int Start, int Draw)> grassBatches = [];
        private readonly Dictionary<RenderableLODLights.Group, int> lightDraws = [];
        private int groupCount;
        private int firstLightGroup;

        /// <summary>For tests: called before each step, and may throw.</summary>
        internal Action<CullStep>? AtStep;
        /// <summary>For tests: all is drawn, though in the same way.</summary>
        internal bool DrawsHidden;
        /// <summary>For tests: as if this were all that fits.</summary>
        internal int GroupLimit = MaximumGroups;
        internal Buffer? Arguments => arguments;
        internal Buffer? List => list;
        internal Buffer? SeenLights => seenLights;
        internal IReadOnlyList<JobRow> Jobs => jobs;
        internal IReadOnlyList<DrawRow> Draws => draws;

        public long MemoryUse => sorter.MemoryUse + SizeOf(groups) + SizeOf(starts) + SizeOf(list) + SizeOf(arguments) + SizeOf(seenLights);

        [StructLayout(LayoutKind.Sequential)]
        internal struct JobRow
        {
            public int FirstGroup;
            public int Count;
            public LightKind Kind;
            public uint HourMask;
            public Vector3 BoxMinimum;
            public float Radius;
            public Vector3 BoxSize;
            public float Wind;
            public Vector3 ScaleRange;
            public uint Pad;
        }

        internal enum LightKind : uint
        {
            Point = 1,
            Spot = 2,
            Capsule = 4,
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DrawRow
        {
            public int IndexCount;
            public int Job;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameRow
        {
            public Matrix ViewProj;
            public ViewPlanes Planes;
            public Vector3 CameraPosition;
            public float DepthMargin;
            public Vector2 ViewSize;
            public int LevelCount;
            public int GroupCount;
        }

        public GpuCuller(Device device)
        {
            this.device = device;
            compute = new GpuCompute(device);
            sorter = new GpuSorter(device, compute);
            // as in BasicShader.SetVertexShader. No other grass has been seen
            Add("GrassVS_PNCT", VertexType.Default, VertexType.PNCH2);
            Add("GrassVS_PNCCT", VertexType.PNCCT);
            Add("GrassVS_PNCTX", VertexType.DefaultEx, VertexType.PCCH2H4);
            Add("GrassVS_PNCCTX", VertexType.PNCCTX);
        }

        private void Add(string name, params ReadOnlySpan<VertexType> types)
        {
            var shader = new VertexShader(device, PathUtil.ReadAllBytes("Shaders\\" + name + ".cso"));
            vertexShaders.Add(shader);
            foreach (var type in types)
            {
                grassShaders.Add(type, shader);
            }
        }

        private static long SizeOf(Buffer? buffer)
        {
            return buffer?.Description.SizeInBytes ?? 0;
        }

        /// <summary>Forgets what was found in the last frame.</summary>
        public void Clear()
        {
            jobs.Clear();
            draws.Clear();
            grassSources.Clear();
            lightSources.Clear();
            grassBatches.Clear();
            lightDraws.Clear();
            groupCount = 0;
            firstLightGroup = 0;
        }

        /// <summary>Finds out which of these can be seen. Has to come before anything that they are drawn with is bound.</summary>
        /// <param name="world">Knows what is in front, if it has looked.</param>
        /// <param name="wind">As the grass is drawn with.</param>
        /// <param name="indexCounts">Of the volume of a light of each type.</param>
        public void Cull(DeviceContext context, Camera camera, GpuWorld? world, Vector4 wind, float hour, List<RenderableInstanceBatchInst> grass, List<RenderableLODLights> lights,
            Func<LightType, int>? indexCounts)
        {
            Clear();
            foreach (var batch in grass)
            {
                var draw = draws.Count;
                grassBatches.Add(AddGrass(batch, wind) ? (jobs[^1].FirstGroup * GroupSize, draw) : (-1, -1));
            }
            firstLightGroup = groupCount;
            if (indexCounts != null)
            {
                foreach (var item in lights)
                {
                    foreach (var group in item.Groups)
                    {
                        AddLights(group, 1u << ((int)hour % 24), indexCounts(group.Type));
                    }
                }
            }
            if (jobs.Count == 0)
            {
                return;
            }
            AtStep?.Invoke(CullStep.Mark);
            try
            {
                compute.Begin(context);
                GpuScene.Grow(device, ref groups, groupCount, 3 * sizeof(uint));
                GpuScene.Grow(device, ref starts, groupCount + 1, sizeof(uint));
                GpuScene.Grow(device, ref arguments, draws.Count, IndirectCommands.PlainDrawStride);
                GrowList(firstLightGroup * GroupSize);
                GrowLights((groupCount - firstLightGroup) * GroupSize);
                var jobTable = GpuWorld.Write<JobRow>(context, CollectionsMarshal.AsSpan(jobs));
                var levels = world is { HasPyramid: true } && !DrawsHidden ? world.DepthLevels.Count : 0;
                var row = new FrameRow
                {
                    ViewProj = Matrix.Transpose(camera.ViewProjMatrix),
                    Planes = DrawsHidden ? default : new ViewPlanes(camera.ViewProjMatrix),
                    CameraPosition = camera.Position,
                    DepthMargin = camera.IsOrthographic || camera.IsMapView ? 1e-6f : 0,
                    LevelCount = levels,
                    GroupCount = groupCount,
                };
                if (levels > 0)
                {
                    var size = world!.OcclusionDepth!.Description;
                    row.ViewSize = new Vector2(size.Width, size.Height);
                }
                compute.SetFrame(GpuWorld.Write<FrameRow>(context, new ReadOnlySpan<FrameRow>(in row)));
                compute.SetResource(1, jobTable);
                compute.SetResource(2, jobTable); // read by nobody if there is no pyramid
                compute.SetResource(3, levels > 0 ? world!.WriteLevels(context) : jobTable);
                var pyramid = levels > 0 ? world!.Pyramid : null;

                if (grassSources.Count > 0)
                {
                    compute.Start(grassShader, [null, null, pyramid], [groups, starts]);
                    for (var i = 0; i < grassSources.Count; i++)
                    {
                        compute.SetResource(0, grassSources[i].Buffer!.BufferCore.Address);
                        compute.Dispatch(GpuWorld.Groups(jobs[i].Count, GroupSize), (uint)i, 0, 0);
                    }
                }
                if (lightSources.Count > 0)
                {
                    compute.Start(lightShader, [null, null, pyramid], [groups, starts]);
                    RunLights(false);
                }
                sorter.Sum(starts!, groupCount + 1);

                AtStep?.Invoke(CullStep.Write);
                compute.Run(listShader, firstLightGroup, 0, 0, 0, [groups, null, starts], [list]);
                if (lightSources.Count > 0)
                {
                    compute.Start(copyShader, [null, null, groups, starts], [seenLights]);
                    RunLights(true);
                }
                compute.SetResource(0, GpuWorld.Write<DrawRow>(context, CollectionsMarshal.AsSpan(draws)));
                compute.Run(drawShader, GpuWorld.Groups(draws.Count, 64), (uint)draws.Count, 0, 0, [null, null, starts], [arguments]);

                // all at once, and not one before each draw
                context.RequireState(arguments!, D12.ResourceStates.IndirectArgument);
                if (list != null)
                {
                    context.RequireState(list, StateTracker.ShaderRead);
                }
                if (seenLights != null)
                {
                    context.RequireState(seenLights, StateTracker.ShaderRead);
                }
                context.States.Flush();
            }
            finally
            {
                compute.End();
            }
        }

        private void RunLights(bool copies)
        {
            for (var i = 0; i < lightSources.Count; i++)
            {
                var job = grassSources.Count + i;
                compute.SetResource(0, lightSources[i].Buffer!.Buffer!.BufferCore.Address);
                if (copies)
                {
                    compute.SetWritten(0, seenLights!, GetLightStart(job) * LightSize);
                }
                compute.Dispatch(GpuWorld.Groups(jobs[job].Count, GroupSize), (uint)job, 0, 0);
            }
        }

        private void GrowList(int count)
        {
            if (count == 0)
            {
                return;
            }
            var old = list;
            GpuScene.Grow(device, ref list, count, sizeof(uint));
            if (list != old || listView == null)
            {
                listView?.Dispose();
                listView = null;
                listView = DXUtility.CreateShaderResourceView(device, list!, Format.Unknown, SharpDX.Direct3D.ShaderResourceViewDimension.Buffer, 0, 0, list!.Description.SizeInBytes / sizeof(uint), 0);
            }
        }

        private void GrowLights(int count)
        {
            if (count == 0)
            {
                return;
            }
            var old = seenLights;
            GpuScene.Grow(device, ref seenLights, count, LightSize);
            if (seenLights != old)
            {
                ForgetLightViews();
            }
        }

        private void ForgetLightViews()
        {
            foreach (var view in lightViews.Values)
            {
                view.Dispose();
            }
            lightViews.Clear();
        }

        /// <summary>Where the lights of a job are, among all that are drawn.</summary>
        private int GetLightStart(int job)
        {
            return (jobs[job].FirstGroup - firstLightGroup) * GroupSize;
        }

        private bool AddJob(in JobRow job)
        {
            var needed = GpuWorld.Groups(job.Count, GroupSize);
            if (needed > GroupLimit - groupCount)
            {
                return false;
            }
            var row = job;
            row.FirstGroup = groupCount;
            jobs.Add(row);
            groupCount += needed;
            return true;
        }

        /// <returns>False if it has to be drawn in another way.</returns>
        private bool AddGrass(in RenderableInstanceBatchInst grass, Vector4 wind)
        {
            var batch = grass.Batch;
            if (batch.GrassInstanceBuffer?.Buffer == null || batch.InstanceCount != batch.GrassInstanceBuffer.StructCount)
            {
                return false;
            }
            var radius = 0f;
            var bends = false;
            foreach (var model in grass.Renderable.HDModels)
            {
                foreach (var geometry in model.Geometries)
                {
                    if (geometry.Bounds is not { } bounds || !grassShaders.ContainsKey(geometry.VertexType))
                    {
                        return false;
                    }
                    radius = Math.Max(radius, Vector3.Max(Abs(bounds.Min), Abs(bounds.Max)).Length());
                    bends |= geometry.EnableWind;
                }
            }
            if (!AddJob(new JobRow
            {
                Count = batch.InstanceCount,
                BoxMinimum = batch.AABBMin,
                BoxSize = batch.AABBMax - batch.AABBMin,
                Radius = radius,
                // the most of windBendParam in GetGrassInstancePosition
                Wind = bends ? (1 + Math.Abs(wind.W)) * Math.Abs(wind.Z) * new Vector2(wind.X, wind.Y).Length() : 0,
                ScaleRange = batch.Key.Batch.ScaleRange,
            }))
            {
                return false;
            }
            grassSources.Add(batch.GrassInstanceBuffer);
            foreach (var model in grass.Renderable.HDModels)
            {
                foreach (var geometry in model.Geometries)
                {
                    draws.Add(new DrawRow { IndexCount = geometry.IndexCount, Job = jobs.Count - 1 });
                }
            }
            return true;

            static Vector3 Abs(Vector3 value) => new(Math.Abs(value.X), Math.Abs(value.Y), Math.Abs(value.Z));
        }

        private void AddLights(RenderableLODLights.Group group, uint hour, int indexCount)
        {
            if (group.Buffer != null && !lightDraws.ContainsKey(group) && AddJob(new JobRow { Count = group.Lights.Length, Kind = (LightKind)group.Type, HourMask = hour }))
            {
                lightSources.Add(group);
                lightDraws.Add(group, draws.Count);
                draws.Add(new DrawRow { IndexCount = indexCount, Job = jobs.Count - 1 });
            }
        }

        /// <summary>Where the list of a batch starts, of those given to <see cref="Cull"/>, or -1 if there is none.</summary>
        public int GetGrassStart(int batch)
        {
            return batch < grassBatches.Count ? grassBatches[batch].Start : -1;
        }

        /// <summary>Draws a mesh of a batch, for which everything else is bound.</summary>
        /// <param name="number">Of the mesh, among all of the batch.</param>
        /// <returns>False if nothing was drawn.</returns>
        public bool DrawGrass(DeviceContext context, int batch, int number, RenderableGeometry geometry)
        {
            context.VertexShader.Set(grassShaders[geometry.VertexType]);
            context.VertexShader.SetShaderResource(3, listView);
            AtStep?.Invoke(CullStep.Grass);
            return geometry.RenderIndirect(context, arguments!, (grassBatches[batch].Draw + number) * IndirectCommands.PlainDrawStride);
        }

        /// <summary>What is drawn of these lights, or -1 if all of them are.</summary>
        public int GetLightDraw(RenderableLODLights.Group group)
        {
            return lightDraws.GetValueOrDefault(group, -1);
        }

        /// <summary>The lights of such a draw, from the first on.</summary>
        public ShaderResourceView GetLightView(int draw)
        {
            var start = GetLightStart(draws[draw].Job);
            if (!lightViews.TryGetValue(start, out var view))
            {
                view = DXUtility.CreateShaderResourceView(device, seenLights!, Format.Unknown, SharpDX.Direct3D.ShaderResourceViewDimension.Buffer, 0, 0,
                    (seenLights!.Description.SizeInBytes / LightSize) - start, start);
                lightViews.Add(start, view);
            }
            return view;
        }

        public void Dispose()
        {
            sorter.Dispose();
            ForgetLightViews();
            foreach (var shader in vertexShaders)
            {
                shader.Dispose();
            }
            listView?.Dispose();
            foreach (var buffer in new[] { groups, starts, list, arguments, seenLights })
            {
                buffer?.Dispose();
            }
        }
    }
}
