using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Grass and lights of all kinds with arbitrary properties, and something to stand on and to shine at.</summary>
internal static class DetailScene
{
    private const uint GrassShader = 916743331;

    /// <summary>All vertices that grass can have a list for.</summary>
    public static readonly VertexType[] GrassTypes = [VertexType.PNCCT, VertexType.Default, VertexType.PNCH2, VertexType.DefaultEx, VertexType.PCCH2H4, VertexType.PNCCTX];

    public static readonly LightType[] LightTypes = [LightType.Point, LightType.Spot, LightType.Capsule];

    /// <summary>A place on the ground, for a scene that is 80 units wide.</summary>
    public static Vector3 NextPlace(Random random, float height = 0) => new(random.NextFloat(-40, 40), random.NextFloat(-40, 40), random.NextFloat(0, height));

    public static Quaternion Turn(Random random) => Quaternion.RotationYawPitchRoll(random.NextFloat(0, 6), random.NextFloat(0, 6), random.NextFloat(0, 6));

    /// <summary>The ground and some boxes on it.</summary>
    public static Placed[] CreateSolids(TestDevice test, Random random, Vector3 origin, int count = 30)
    {
        var boxes = Enumerable.Range(0, 4).Select(i => TestModels.Create(test.Device, TestModels.Box(test.Device, texture: TestModels.Texture(test.Device, 70 + i, false, solid: true), solid: true))).ToArray();
        var result = new List<Placed> { new(boxes[0], origin - new Vector3(0, 0, 1)) { Entity = null, Scale = new Vector3(90, 90, 1) } };
        for (var i = 0; i < count; i++)
        {
            result.Add(new Placed(boxes[i % 4], origin + NextPlace(random, 4)) { Entity = null, Scale = new Vector3(random.NextFloat(0.5f, 4)), Orientation = Turn(random) });
        }
        return [.. result];
    }

    /// <param name="count">Of the instances.</param>
    /// <param name="meshes">Of the model, which are drawn one after the other.</param>
    public static RenderableInstanceBatchInst CreateGrass(TestDevice test, Random random, Vector3 centre, int count, VertexType type, int meshes = 1, float size = 0)
    {
        var extent = new Vector3(random.NextFloat(1, 15), random.NextFloat(1, 15), random.NextFloat(0, 2));
        var batch = new YmapGrassInstanceBatch
        {
            Batch = new rage__fwGrassInstanceListDef { ScaleRange = new Vector3(random.NextFloat(0.4f, 1), random.NextFloat(1, 1.8f), random.NextFloat(0, 0.4f)), lodDist = 200, LodFadeStartDist = 100, LodInstFadeRange = 1 },
            Position = centre,
            AABBMin = centre - extent,
            AABBMax = centre + extent,
            Instances = [.. Enumerable.Range(0, count).Select(_ => new rage__fwGrassInstanceListDef__InstanceData
            {
                Position = new ArrayOfUshorts3 { u0 = (ushort)random.Next(65536), u1 = (ushort)random.Next(65536), u2 = (ushort)random.Next(65536) },
                NormalX = (byte)random.Next(256), // some are longer than one, for which the shader finds no height
                NormalY = (byte)random.Next(256),
                Color = new ArrayOfBytes3 { b0 = (byte)random.Next(256), b1 = (byte)random.Next(256), b2 = (byte)random.Next(256) },
                Scale = (byte)random.Next(256),
                Ao = (byte)random.Next(256),
            })],
        };
        var renderable = new RenderableInstanceBatch();
        renderable.Init(batch);
        renderable.Load(test.Device);
        var fields = type switch
        {
            VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
            VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
            _ => VertexDeclarationTypes.GTAV1,
        };
        var geometries = Enumerable.Range(0, meshes).Select(i =>
        {
            var half = size > 0 ? size : random.NextFloat(0.1f, 0.4f);
            var result = TestModels.Box(test.Device, type, fields, GrassShader, texture: TestModels.Texture(test.Device, random.Next(), random.Next(2) == 0), size: half, solid: true, offset: new Vector3(random.NextFloat(-0.2f, 0.2f), 0, half));
            result.EnableWind = i == 0;
            return result;
        }).ToArray();
        return new RenderableInstanceBatchInst { Batch = renderable, Renderable = TestModels.Create(test.Device, geometries) };
    }

    /// <summary>A map with these lights, and the one whose list of distant lights they belong to.</summary>
    public static YmapFile CreateLodLights(params YmapLODLight[] lights)
    {
        var parent = new YmapFile { DistantLODLights = new YmapDistantLODLights() };
        parent.DistantLODLights.Ymap = parent;
        var ymap = new YmapFile { Parent = parent };
        ymap.LODLights = new YmapLODLights { Ymap = ymap };
        SetLights(ymap, lights);
        return ymap;
    }

    public static void SetLights(YmapFile ymap, YmapLODLight[] lights)
    {
        for (var i = 0; i < lights.Length; i++)
        {
            (lights[i].LodLights, lights[i].DistLodLights, lights[i].Index) = (ymap.LODLights, ymap.Parent!.DistantLODLights, i);
        }
        ymap.LODLights!.LodLights = lights;
    }

    public static RenderableLODLights Load(TestDevice test, YmapFile ymap)
    {
        var result = new RenderableLODLights();
        result.Init(ymap);
        result.Load(test.Device);
        return result;
    }

    /// <param name="hours">Those at which it is on, or none for arbitrary ones.</param>
    public static YmapLODLight NextLodLight(Random random, Vector3 position, LightType type, uint hours = 0)
    {
        var result = new YmapLODLight
        {
            Position = position,
            Direction = Turn(random).Multiply(Vector3.UnitZ),
            Colour = new SharpDX.Color(random.Next(256), random.Next(256), random.Next(256), random.Next(20, 256)),
            Falloff = random.Next(4) == 0 ? random.NextFloat(5, 30) : random.NextFloat(0.3f, 5),
            FalloffExponent = random.NextFloat(0, 40),
            TimeAndStateFlags = hours != 0 ? hours : (uint)random.Next(1 << 24) | (uint)random.Next(1 << 24),
            Hash = (uint)random.Next(),
            ConeInnerAngle = (byte)random.Next(60),
            ConeOuterAngleOrCapExt = (byte)random.Next(5, type == LightType.Spot && random.Next(5) == 0 ? 200 : 125), // some cones are more than half a sphere
            Enabled = random.Next(6) > 0,
        };
        result.Type = type;
        result.UpdateTangentsAndOrientation();
        return result;
    }

    /// <summary>A light of a model.</summary>
    /// <param name="texture">That it projects, or null.</param>
    public static RenderableLightInst NextLight(Random random, Vector3 position, LightType type, RenderableTexture? texture = null)
    {
        var direction = Turn(random).Multiply(Vector3.UnitZ);
        var light = new RenderableLight();
        light.Init(new CLightAttr
        {
            Type = type,
            Position = new Vector3(random.NextFloat(-1, 1), random.NextFloat(-1, 1), random.NextFloat(-1, 1)),
            Direction = direction,
            Tangent = Vector3.Normalize(direction.GetPerpVec()),
            ColorR = (byte)random.Next(256),
            ColorG = (byte)random.Next(256),
            ColorB = (byte)random.Next(256),
            Intensity = random.NextFloat(1, 20),
            Falloff = random.Next(4) == 0 ? random.NextFloat(5, 30) : random.NextFloat(0.3f, 5),
            FalloffExponent = random.NextFloat(0, 40),
            ConeInnerAngle = random.NextFloat(0, 60),
            ConeOuterAngle = random.NextFloat(3, 100),
            Extents = new Vector3(random.NextFloat(0, 12), 1, 1),
            TimeFlags = random.Next(3) == 0 ? (uint)random.Next(1 << 24) : 0,
            Flags = random.Next(4) == 0 ? 0x40000u : 0,
            CullingPlaneNormal = Turn(random).Multiply(Vector3.UnitZ),
            CullingPlaneOffset = random.NextFloat(-1, 1),
        });
        light.RenderableProjectedTexture = texture;
        return new RenderableLightInst { EntityPosition = position, EntityRotation = Turn(random), Light = light };
    }

    /// <summary>Fills all lists of a view.</summary>
    /// <param name="maps">With lights of all three kinds.</param>
    public static void AddDetails(TestDevice test, Random random, WorldRig rig, Vector3 origin, int batches = 9, int maps = 3, int lights = 60)
    {
        for (var i = 0; i < batches; i++)
        {
            // one group, or a few of which the last is not full
            rig.Grass.Add(CreateGrass(test, random, origin + NextPlace(random), i % 3 == 0 ? random.Next(1, 65) : random.Next(65, 700), GrassTypes[i % GrassTypes.Length], 1 + i % 3));
        }
        for (var i = 0; i < maps && rig.Shaders.DefScene != null; i++)
        {
            rig.LodLights.Add(Load(test, CreateLodLights([.. Enumerable.Range(0, 100 + i * 50).Select(_ => NextLodLight(random, origin + NextPlace(random, 6), LightTypes[random.Next(i == 2 ? 2 : 3)]))])));
        }
        var textures = Enumerable.Range(0, 3).Select(i => TestModels.Texture(test.Device, 90 + i, false)).ToArray();
        for (var i = 0; i < lights && rig.Shaders.DefScene != null; i++)
        {
            rig.Lights.Add(NextLight(random, origin + NextPlace(random, 6), LightTypes[random.Next(8) == 0 ? random.Next(3) : i / 7 % 3], random.Next(7) == 0 ? textures[i % 3] : null));
        }
    }

    /// <summary>What a frame looks like. The first is what is lit, if there is any light.</summary>
    public static Picture[] Read(WorldRig rig)
    {
        return rig.Shaders.DefScene != null ? [rig.ReadLit(), rig.Read()] : [rig.Read(), rig.ReadDepth()];
    }

    public static void AssertSame(Picture[] expected, Picture[] actual, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            actual[i].AssertSame(expected[i], $"{what} Picture {i}.");
        }
    }
}
