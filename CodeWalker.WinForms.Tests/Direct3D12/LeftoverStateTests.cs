using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// What an object looks like must not depend on what was drawn before it. Each test draws an object after another one
/// that leaves something behind, and has to get the same picture as without it.
/// </summary>
[Collection(Direct3D12Collection.Name)]
public class LeftoverStateTests
{
    private const uint NormalSpecDetail = 505619005;
    private const uint SpecOnlyDecal = 3880384844;
    private const uint TreesLod2 = 4113118754;
    private const uint Terrain = 2131453483;
    private const uint TreesLod2Name = 1874959840;

    private static readonly Vector3 inFront = new(0, 6, 0);
    private static readonly Vector3 behind = new(0, -40, 0);

    private static void Check(TestDevice test, RenderableGeometry[] before, RenderableGeometry geometry, Action<WorldRig>? prepare = null, bool deferred = true)
    {
        using var alone = new WorldRig(test, false, deferred, shadows: false);
        using var after = new WorldRig(test, false, deferred, shadows: false);
        prepare?.Invoke(alone);
        prepare?.Invoke(after);
        var renderable = TestModels.Create(test.Device, geometry);
        var polluter = TestModels.Create(test.Device, before);
        var expected = alone.DrawAndRead(new Placed(renderable, inFront));
        if (deferred)
        {
            Assert.InRange(expected.Covered, 500, expected.Width * expected.Height);
        }
        after.DrawAndRead(new Placed(polluter, behind), new Placed(renderable, inFront)).AssertSame(expected);
        Assert.Contains(after.Shaders.RenderBuckets, bucket => bucket.Batches.Values.Any(batch => batch.Geometries.Count == 1 + before.Length));
    }

    private static RenderableGeometry Box(TestDevice test, uint shader, VertexType type = VertexType.DefaultEx, byte bucket = 0, params (ShaderParamNames, RenderableTexture?)[] textures)
    {
        var geometry = TestModels.Box(test.Device, type, shader: shader, bucket: bucket);
        geometry.DrawableGeom!.Shader!.Name = shader;
        geometry.specularIntensityMult = 0.7f;
        geometry.detailSettings = new Vector4(0.6f, 0.5f, 3, 3);
        geometry.HardAlphaBlend = 0;
        TestModels.SetTextures(geometry, textures);
        return geometry;
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Amd, true)]
    [AdapterData(TestAdapter.Amd, false)]
    public void ANormalOrSpecularMapIsOnlyReadByItsMaterial(TestAdapter adapter, bool deferred)
    {
        using var test = new TestDevice(adapter);
        var diffuse = TestModels.Texture(test.Device, 1);
        var polluter = Box(test, NormalSpecDetail, textures: [(ShaderParamNames.DiffuseSampler, diffuse), (ShaderParamNames.BumpSampler, TestModels.Texture(test.Device, 2, false)), (ShaderParamNames.SpecSampler, TestModels.Texture(test.Device, 3, false))]);
        var detail = Box(test, NormalSpecDetail, textures: [(ShaderParamNames.DiffuseSampler, diffuse), (ShaderParamNames.DetailSampler, TestModels.Texture(test.Device, 4, false))]);
        Check(test, [polluter], detail, deferred: deferred);
        // the detail is as strong as the alpha of the specular map
        var bump = Box(test, NormalSpecDetail, textures: [(ShaderParamNames.DiffuseSampler, diffuse), (ShaderParamNames.BumpSampler, TestModels.Texture(test.Device, 5, false)), (ShaderParamNames.DetailSampler, TestModels.Texture(test.Device, 4, false))]);
        Check(test, [polluter], bump, deferred: deferred);

        var decals = Box(test, SpecOnlyDecal, bucket: 2, textures: [(ShaderParamNames.DiffuseSampler, diffuse), (ShaderParamNames.BumpSampler, TestModels.Texture(test.Device, 2, false)), (ShaderParamNames.SpecSampler, TestModels.Texture(test.Device, 3, false))]);
        var plain = Box(test, SpecOnlyDecal, bucket: 2, textures: [(ShaderParamNames.DiffuseSampler, diffuse)]);
        plain.SpecOnly = decals.SpecOnly = true;
        CheckDecal(test, decals, plain, deferred);
    }

    // a decal writes no depth, so there has to be something below it
    private static void CheckDecal(TestDevice test, RenderableGeometry before, RenderableGeometry geometry, bool deferred)
    {
        using var alone = new WorldRig(test, false, deferred, shadows: false);
        using var after = new WorldRig(test, false, deferred, shadows: false);
        var ground = new Placed(TestModels.Create(test.Device, Box(test, NormalSpecDetail)), inFront);
        var decal = new Placed(TestModels.Create(test.Device, geometry), inFront);
        var expected = alone.DrawAndRead(ground, decal);
        after.DrawAndRead(ground, new Placed(TestModels.Create(test.Device, before), behind), decal).AssertSame(expected);
        Assert.False(alone.DrawAndRead(ground).SameAs(expected));
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Amd, true)]
    [AdapterData(TestAdapter.Amd, false)]
    public void ASecondTextureCanBeThereBeforeTheFirst(TestAdapter adapter, bool deferred)
    {
        using var test = new TestDevice(adapter);
        var polluter = Box(test, NormalSpecDetail, textures: [(ShaderParamNames.DiffuseSampler, TestModels.Texture(test.Device, 1, false))]);
        var loading = Box(test, NormalSpecDetail, VertexType.PNCTTX, 0, (ShaderParamNames.DiffuseSampler, TestModels.Loading()), (ShaderParamNames.DiffuseSampler2, TestModels.Texture(test.Device, 2, false)));
        Check(test, [polluter], loading, deferred: deferred);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Amd, true)]
    [AdapterData(TestAdapter.Amd, false)]
    public void TerrainLayersThatAreMissingAreFlat(TestAdapter adapter, bool deferred)
    {
        using var test = new TestDevice(adapter);
        var diffuse = TestModels.Texture(test.Device, 1, false);
        var normal = TestModels.Texture(test.Device, 2, false);
        var other = TestModels.Texture(test.Device, 3, false);
        (ShaderParamNames, RenderableTexture?)[] layers = [(ShaderParamNames.TextureSampler_layer0, diffuse), (ShaderParamNames.TextureSampler_layer1, other), (ShaderParamNames.TextureSampler_layer2, diffuse),
            (ShaderParamNames.TextureSampler_layer3, other), (ShaderParamNames.lookupSampler, other)];
        var polluter = Box(test, Terrain, VertexType.PNCCTTX, textures: [.. layers, (ShaderParamNames.BumpSampler, normal), (ShaderParamNames.BumpSampler_layer0, normal), (ShaderParamNames.BumpSampler_layer1, normal),
            (ShaderParamNames.BumpSampler_layer2, normal), (ShaderParamNames.BumpSampler_layer3, normal), (ShaderParamNames.heightMapSamplerLayer0, other), (ShaderParamNames.heightMapSamplerLayer1, other),
            (ShaderParamNames.heightMapSamplerLayer2, other), (ShaderParamNames.heightMapSamplerLayer3, other)]);
        var partly = Box(test, Terrain, VertexType.PNCCTTX, textures: [.. layers, (ShaderParamNames.BumpSampler_layer0, normal), (ShaderParamNames.BumpSampler_layer2, TestModels.Loading()), (ShaderParamNames.heightMapSamplerLayer1, other)]);
        partly.heightScale1 = polluter.heightScale0 = polluter.heightScale2 = 0.05f;
        Check(test, [polluter], partly, deferred: deferred);

        // the replacement is as flat as a texture with exactly the middle in it
        var flat = new RenderableTexture { IsLoaded = true, Texture2D = null, ShaderResourceView = TestScene.Pixel(test.Device, new System.Numerics.Vector4(0.5f, 0.5f, 1, 1)) };
        var whole = Box(test, Terrain, VertexType.PNCCTTX, textures: [.. layers, (ShaderParamNames.BumpSampler, flat), (ShaderParamNames.BumpSampler_layer0, normal), (ShaderParamNames.BumpSampler_layer1, flat),
            (ShaderParamNames.BumpSampler_layer2, flat), (ShaderParamNames.BumpSampler_layer3, flat), (ShaderParamNames.heightMapSamplerLayer1, other)]);
        whole.heightScale1 = partly.heightScale1;
        using var rig = new WorldRig(test, false, deferred, shadows: false);
        var expected = rig.DrawAndRead(new Placed(TestModels.Create(test.Device, whole), inFront));
        rig.DrawAndRead(new Placed(TestModels.Create(test.Device, partly), inFront)).AssertSame(expected);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Amd, true)]
    [AdapterData(TestAdapter.Amd, false)]
    public void TreeBillboardsDoNotKeepTheParametersOfTheLast(TestAdapter adapter, bool deferred)
    {
        using var test = new TestDevice(adapter);
        var texture = TestModels.Texture(test.Device, 1);
        RenderableGeometry Tree(params (ShaderParamNames Name, Vector4 Value)[] parameters)
        {
            var geometry = Box(test, TreesLod2, VertexType.PNCCTTTT, 0, (ShaderParamNames.DiffuseSampler, texture));
            var shader = geometry.DrawableGeom!.Shader!;
            shader.Name = TreesLod2Name;
            shader.EntriesBlock = Entries(shader, parameters);
            return geometry;
        }
        (ShaderParamNames, Vector4)[] normal = [(ShaderParamNames.treeLod2Normal, new Vector4(0, 0, 1, 1))];
        (ShaderParamNames, Vector4)[] size = [(ShaderParamNames.treeLod2Params, new Vector4(2, 2, 0, 0))];
        var whole = Tree([.. normal, .. size]);
        using var alone = new WorldRig(test, false, deferred, shadows: false);
        using var after = new WorldRig(test, false, deferred, shadows: false);
        var polluter = new Placed(TestModels.Create(test.Device, whole), behind);
        var seen = alone.DrawAndRead(new Placed(polluter.Renderable, inFront));
        foreach (var part in new[] { normal, size })
        {
            var tree = new Placed(TestModels.Create(test.Device, Tree(part)), inFront);
            var expected = alone.DrawAndRead(tree);
            Assert.False(seen.SameAs(expected));
            after.DrawAndRead(polluter, tree).AssertSame(expected);
        }
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AGeometryDoesNotGetTheBonesOfTheLastOne(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var nowhere = new Matrix3_s[255];
        CheckSkinned(test, null, own =>
        {
            var withBones = TestModels.Box(test.Device, VertexType.PBBNCT);
            withBones.BoneTransforms = nowhere;
            return TestModels.Create(test.Device, withBones, own);
        });
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void AModelDoesNotGetTheClothOfTheLastOne(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var random = new Random(5);
        var cloth = new ClothInstance { Vertices = [.. Enumerable.Range(0, 254).Select(_ => new Vector4(random.NextFloat(-2, 2), random.NextFloat(-2, 2), random.NextFloat(-2, 2), 1))] };
        CheckSkinned(test, () =>
        {
            var before = TestModels.Create(test.Device, TestModels.Box(test.Device, VertexType.PBBNCT, bones: 0x01FF0200));
            before.Cloth = cloth;
            return before;
        }, own => TestModels.Create(test.Device, own), 0x01FF0200);
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ThePassesDoNotGetTheBonesOfEachOther(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        using var rig = new WorldRig(test, false);
        var skinned = new Placed(TestModels.Create(test.Device, TestModels.Box(test.Device, VertexType.PBBNCT)), inFront);
        var expected = rig.DrawAndRead(skinned);
        var expectedShadow = rig.ReadShadows();
        var other = TestModels.Create(test.Device, TestModels.Box(test.Device, VertexType.PBBNCT));
        other.Skeleton = new crSkeletonData { BoneTransforms = new Matrix3_s[255] }; // all zero, so it is not to be seen
        for (var i = 0; i < 2; i++)
        {
            rig.DrawAndRead(skinned, new Placed(other, inFront)).AssertSame(expected);
            Assert.Equal(expectedShadow, rig.ReadShadows());
            rig.DrawAndRead(skinned).AssertSame(expected);
        }
    }

    [Theory]
    [AdapterData(TestAdapter.Nvidia, true)]
    [AdapterData(TestAdapter.Nvidia, false)]
    [AdapterData(TestAdapter.Amd, true)]
    [AdapterData(TestAdapter.Amd, false)]
    public void GrassIsNotInsideWhenTheLastObjectWas(TestAdapter adapter, bool deferred)
    {
        using var test = new TestDevice(adapter);
        using var rig = new WorldRig(test, false, deferred, shadows: false);
        rig.Grass.Add(TestModels.Grass(test.Device, inFront));
        var box = TestModels.Create(test.Device, Box(test, 0));
        var expected = rig.DrawAndRead(new Placed(box, behind));
        if (deferred)
        {
            Assert.InRange(expected.Covered, 200, expected.Width * expected.Height);
        }
        rig.DrawAndRead(new Placed(box, behind) { Interior = true }).AssertSame(expected);
    }

    // both passes, because each has its own copy of the bones
    private static void CheckSkinned(TestDevice test, Func<Renderable>? before, Func<RenderableGeometry, Renderable> create, uint bones = 0)
    {
        var skinned = TestModels.Box(test.Device, VertexType.PBBNCT, bones: bones);
        using var alone = new WorldRig(test, false);
        using var after = new WorldRig(test, false);
        Placed[] polluters = before == null ? [] : [new Placed(before(), inFront) { Scale = Vector3.Zero }]; // drawn, but not to be seen
        var expected = alone.DrawAndRead(new Placed(TestModels.Create(test.Device, skinned), inFront));
        var expectedShadow = alone.ReadShadows();
        after.DrawAndRead([.. polluters, new Placed(create(skinned), inFront)]).AssertSame(expected);
        Assert.Equal(expectedShadow, after.ReadShadows());
        if (before == null)
        {
            Assert.InRange(expected.Covered, 500, expected.Width * expected.Height);
            Assert.Contains(expectedShadow, depth => depth is not (0 or 1));
        }
    }

    internal static grcInstanceDataEntriesBlock Entries(grcInstanceData shader, (ShaderParamNames Name, Vector4 Value)[] parameters)
    {
        return new grcInstanceDataEntriesBlock
        {
            Owner = shader,
            Entries = [.. parameters.Select(parameter => new grcInstanceData.Entry { Count = 1, Data = parameter.Value })],
            NameHashes = [.. parameters.Select(parameter => (MetaName)(uint)parameter.Name)],
        };
    }
}
