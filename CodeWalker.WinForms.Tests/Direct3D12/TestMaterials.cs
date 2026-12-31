using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>Every shader of the game that CodeWalker knows, and geometries with arbitrary values in all that a shader reads.</summary>
internal static class TestMaterials
{
    /// <summary>By what ShaderRenderBucket.GetFamily says before it looks at the render bucket.</summary>
    public static readonly Dictionary<ShaderFamily, uint[]> Shaders = new()
    {
        [ShaderFamily.Basic] =
        [
            0, 413996436, 1581835696, 200682448, 1891750326, 3080824371, 3939256279, 2948410525, 3326705511, 1891558834, 3348158737, 346521853, 1092618307,
            505619005, 10880875, 3376941572, 1315370658, 4246136089, 810202407, 2121232575, 1489449972, 1117835835, 3085209681, 1332909972, 3424303599, 2072061694,
            3564197994, 1808536605, 557170358, 3420295952, 559317884, 2735427639, 1845339284, 601788410, 3756536307, 2988770526, 1728634142, 3362038760,
            1685791092, 2626821864, 2635608835, 443538781, 2049580179, 1193295596, 1434302180, 1897917258, 140448747, 2247429097, 1396339721, 689627308, 873285799,
            3634763545, 1658580369, 129155404, 2067933913, 1084945164, 3052800384, 154074948, 14185869, 753908000, 1107511867, 3274951810, 1009159769, 2045642561,
            1534086746, 4262329590, 60950417, 249472155, 354168229, 617726044, 1138799003, 2162256878, 1337209217, 3106021319, 2837548125, 2094873540, 2405328911,
            2226589567, 364912658, 3030872505, 1930196358, 146667297, 4162395624, 254152173, 3355845283, 4097152976, 4268056926, 3631243954, 457610770, 3621563260,
            430888562, 4118002252, 158342452, 482429992, 4103916155, 1097000161, 1481470665, 2184108982, 4192928948,
        ],
        [ShaderFamily.Cloth] =
        [
            1106229739, 1800418130, 476099326, 170694389, 38543133, 3986926894,
        ],
        [ShaderFamily.Cutout] =
        [
            2219447268, 3091995132, 2617558500,
        ],
        [ShaderFamily.Trees] =
        [
            1530399584, 3190732435, 3959636627, 3187789425, 3339370144, 1264076685, 46387092, 748520668, 807996366, 3300978494, 582493193, 2322653400, 3334613197,
            3192134330, 1224713457, 1229591973, 4265705004, 2245870123,
        ],
        [ShaderFamily.Alpha] =
        [
            2021887493, 1086592620, 1436689415, 4237650253, 1564459451, 763839200, 179247185, 1314864030, 1478174766, 3733846327, 3174327089, 257450439,
            2116642565, 298255408, 181295180, 1896243360, 3724703640, 2161953435, 3203310712,
        ],
        [ShaderFamily.Water] =
        [
            1529202445, 4064804434, 2871265627, 1507348828, 3945561843, 4234404348,
        ],
        [ShaderFamily.Water2] =
        [
            1077877097, 3053856997, 3066724854, 1471966282,
        ],
        [ShaderFamily.Glass] =
        [
            3928756789, 4018753208, 2800545026, 1263059426, 3398951093, 1520288031, 3924045432, 837003310, 485710087, 1359281054, 4237090538, 430314084,
            2866652360, 2055615352, 3096299666, 588619930,
        ],
        [ShaderFamily.Decal] =
        [
            3140040342, 1093522222, 3948167519, 3880384844, 341123999, 2918136469, 2698880237, 600733812, 1145906525, 1342302630, 2269053854, 108580378,
            2189252961, 992110385, 941334042, 2739041469, 3606424483, 2842248626, 3717415672, 2457676400, 2655725442, 2706821972, 1851110504, 1041778472,
            1462664157, 15603050,
        ],
        [ShaderFamily.TreesLod] =
        [
            4113118754,
        ],
        [ShaderFamily.Terrain] =
        [
            2131453483, 404312839, 1196319128, 1539365454, 2415127391, 4024079163, 1437909171, 1185891401, 3254053796, 1567099655, 3908107877, 341330913,
            673057355, 1046220944, 2344506399, 3444846649, 3369161623, 1003015712, 1927591706, 3550605441,
        ],
        [ShaderFamily.Cable] =
        [
            3854885487,
        ],
        [ShaderFamily.GrassFur] =
        [
            3333227093, 4256676773,
        ],
        [ShaderFamily.None] =
        [
            83630553, 1238547107, 1695474112,
        ],
    };

    public const uint TreesLod2 = 4113118754;
    private const uint TreesLod2Name = 1874959840;

    private static readonly ShaderParamNames[] basicTextures =
    [
        ShaderParamNames.DiffuseSampler, ShaderParamNames.BumpSampler, ShaderParamNames.SpecSampler, ShaderParamNames.DetailSampler, ShaderParamNames.TintPaletteSampler,
        ShaderParamNames.DiffuseSampler2, ShaderParamNames.heightSampler, ShaderParamNames.EnvironmentSampler, ShaderParamNames.DirtSampler,
    ];
    private static readonly ShaderParamNames[] rareTextures =
    [
        ShaderParamNames.PlateBgSampler, ShaderParamNames.PlateBgBumpSampler, ShaderParamNames.AnisoNoiseSpecSampler, ShaderParamNames.TextureSamplerDiffPal,
        ShaderParamNames.distanceMapSampler, ShaderParamNames.DiffuseExtraSampler, ShaderParamNames.FlowSampler, ShaderParamNames.FogSampler, ShaderParamNames.FoamSampler,
    ];
    private static readonly ShaderParamNames[] terrainTextures =
    [
        ShaderParamNames.DiffuseSampler, ShaderParamNames.TextureSampler_layer0, ShaderParamNames.TextureSampler_layer1, ShaderParamNames.TextureSampler_layer2, ShaderParamNames.TextureSampler_layer3,
        ShaderParamNames.lookupSampler, ShaderParamNames.BumpSampler, ShaderParamNames.BumpSampler_layer0, ShaderParamNames.BumpSampler_layer1, ShaderParamNames.BumpSampler_layer2, ShaderParamNames.BumpSampler_layer3,
        ShaderParamNames.heightMapSamplerLayer0, ShaderParamNames.heightMapSamplerLayer1, ShaderParamNames.heightMapSamplerLayer2, ShaderParamNames.heightMapSamplerLayer3, ShaderParamNames.TintPaletteSampler,
    ];

    /// <summary>What was loaded, what was not yet, and what never will be.</summary>
    public static RenderableTexture?[] CreateTextures(Device device, int count, int size = 4)
    {
        return [.. Enumerable.Range(0, count).Select(i => TestModels.Texture(device, i, i % 3 == 0, size << i % 3, size > 4 ? 5 : 1)), TestModels.Loading(), null];
    }

    /// <summary>Gives a geometry other values in everything that a material sets.</summary>
    /// <param name="missing">How many of ten textures are not there.</param>
    public static void Change(RenderableGeometry geometry, Random random, RenderableTexture?[] textures, int missing = 3)
    {
        var shader = geometry.DrawableGeom!.Shader!;
        shader.Name = shader.FileName.Hash == TreesLod2 ? TreesLod2Name : shader.FileName.Hash ^ 1;
        float Next(float from, float to) => from + random.NextSingle() * (to - from);
        Vector4 NextVector(float from, float to) => new(Next(from, to), Next(from, to), Next(from, to), Next(from, to));
        bool Half() => random.Next(2) == 0;

        geometry.IsFragment = Half();
        geometry.IsEmissive = random.Next(4) == 0;
        geometry.EnableWind = random.Next(3) == 0;
        geometry.HardAlphaBlend = Half() ? 0 : Next(0, 0.5f);
        geometry.TreeAlphaScale = Next(0.4f, 1);
        geometry.TreeAlphaTest = Next(0, 0.5f);
        geometry.wetnessMultiplier = Next(0, 1);
        geometry.bumpiness = Next(0, 2);
        geometry.detailSettings = new Vector4(Next(0, 1), Next(0, 1), Next(1, 8), Next(1, 8));
        geometry.specMapIntMask = new Vector3(Next(0, 1), Next(0, 1), Next(0, 1));
        geometry.specularIntensityMult = Next(0, 1);
        geometry.specularFalloffMult = Next(1, 200);
        geometry.specularFresnel = Next(0.5f, 1);
        geometry.specular2Factor = Next(1, 60);
        geometry.WeaponSpecularColour = NextVector(0, 2);
        geometry.heightScale = Half() ? Next(0.01f, 0.05f) : Next(-0.4f, 0.4f);
        geometry.heightBias = Half() ? Next(0, 0.03f) : -0.5f;
        (geometry.heightScale0, geometry.heightScale1, geometry.heightScale2, geometry.heightScale3) = (Next(0, 0.05f), Next(0, 0.05f), Next(0, 0.05f), Next(0, 0.05f));
        (geometry.heightBias0, geometry.heightBias1, geometry.heightBias2, geometry.heightBias3) = (Next(0, 0.02f), Next(0, 0.02f), Next(0, 0.02f), Next(0, 0.02f));
        geometry.WindGlobalParams = NextVector(0, 1);
        geometry.WindOverrideParams = NextVector(0, 1);
        geometry.UmGlobalParams = NextVector(0, 0.3f);
        geometry.globalAnimUV0 = new Vector4(Next(0.5f, 1.5f), Next(-0.2f, 0.2f), Next(0, 1), 0);
        geometry.globalAnimUV1 = new Vector4(Next(-0.2f, 0.2f), Next(0.5f, 1.5f), Next(0, 1), 0);
        geometry.DirtDecalMask = NextVector(0, 1);
        geometry.SpecOnly = random.Next(4) == 0;
        geometry.HDTextureEnable = Half();
        geometry.HairSpecular = NextVector(0, 32);
        geometry.HairColour = NextVector(0, 1);
        geometry.HairNoiseUV = NextVector(0, 3);
        geometry.HairAlphaBias = Next(0, 1);
        typeof(RenderableGeometry).GetProperty(nameof(RenderableGeometry.UsePedSpecular))!.SetValue(geometry, random.Next(4) == 0);

        var names = Shaders[ShaderFamily.Terrain].Contains(shader.FileName.Hash) ? terrainTextures : [.. basicTextures, .. random.GetItems(rareTextures, random.Next(3))];
        names = [.. names.Where(_ => random.Next(10) >= missing)];
        random.Shuffle(names);
        TestModels.SetTextures(geometry, [.. names.Select(name => (name, textures[random.Next(textures.Length)]))]);
        for (var i = 0; i < names.Length; i++)
        {
            geometry.RenderableTexturesHD[i] = random.Next(3) == 0 ? textures[random.Next(textures.Length)] : null;
        }

        if (shader.FileName.Hash == TreesLod2)
        {
            ChangeParameters(geometry, random);
        }
    }

    /// <summary>Other parameters in the file, which only the shader class of distant trees still reads when it draws.</summary>
    public static void ChangeParameters(RenderableGeometry geometry, Random random)
    {
        var shader = geometry.DrawableGeom!.Shader!;
        float Next(float from, float to) => random.NextFloat(from, to);
        Vector4 NextVector(float from, float to) => new(Next(from, to), Next(from, to), Next(from, to), Next(from, to));
        (ShaderParamNames, Vector4)[] parameters =
        [
            .. new (ShaderParamNames, Vector4)[]
            {
                (ShaderParamNames.AlphaTest, NextVector(0, 1)),
                (ShaderParamNames.AlphaScale, NextVector(0, 1)),
                (ShaderParamNames.UseTreeNormals, NextVector(0, 1)),
                (ShaderParamNames.umGlobalParams, NextVector(0, 0.3f)),
                (ShaderParamNames.WindGlobalParams, NextVector(0, 1)),
            }.Where(_ => random.Next(2) == 0),
            (ShaderParamNames.treeLod2Normal, new Vector4(Next(-1, 1), Next(-1, 1), 0.5f, 1)),
            (ShaderParamNames.treeLod2Params, NextVector(1, 3)),
        ];
        shader.EntriesBlock = LeftoverStateTests.Entries(shader, parameters);
    }

    /// <summary>A box with an arbitrary material.</summary>
    public static RenderableGeometry Create(Device device, Random random, RenderableTexture?[] textures, uint shader, byte bucket, VertexType type, int missing = 3)
    {
        var fields = type switch
        {
            VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
            VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
            _ => VertexDeclarationTypes.GTAV1,
        };
        var geometry = TestModels.Box(device, type, fields, shader, bucket);
        Change(geometry, random, textures, missing);
        return geometry;
    }
}
