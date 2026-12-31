using System.Reflection;
using System.Runtime.InteropServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using Xunit;
using Xunit.Abstractions;
using Shader = CodeWalker.Rendering.Shader;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>What the tables of the GPU scene say about each material, against what the old path binds for it.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuMaterialTests(ITestOutputHelper output)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static byte[] Bytes<T>(T value) where T : unmanaged => MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)).ToArray();

    /// <summary>The constants that a shader class has set last.</summary>
    private static T Vars<T>(Shader shader, string name) where T : unmanaged
    {
        var buffer = shader.GetType().GetField(name, Hidden)!.GetValue(shader)!;
        return ((GpuVarsBuffer<T>)buffer).Vars;
    }

    private static VertexDeclarationTypes GetFields(VertexType type) => type switch
    {
        VertexType.PNCH2 => VertexDeclarationTypes.GTAV3,
        VertexType.PCCH2H4 => VertexDeclarationTypes.GTAV2,
        _ => VertexDeclarationTypes.GTAV1,
    };

    [Fact]
    public void EveryMaterialHasTheValuesOfTheOldPath()
    {
        using var test = new TestDevice(TestAdapter.Warp);
        using var rig = new WorldRig(test, true, shadows: false);
        var shaders = rig.Shaders;
        var scene = shaders.GpuScene = new GpuScene(test.Device, shaders);
        var context = test.Context;
        var random = new Random(3);
        var textures = TestMaterials.CreateTextures(test.Device, 12);
        var types = Enum.GetValues<VertexType>();
        var geometries = types.Select(type => TestModels.Box(test.Device, type, GetFields(type))).ToArray();
        var skinned = types.Where(type => VertexTypeGTAV.GetLayout(type, GetFields(type)).Any(element => element.SemanticName == "BLENDINDICES")).ToHashSet();
        var renderable = TestModels.Create(test.Device, geometries);
        var model = renderable.HDModels[0];
        var slots = (Dictionary<ShaderResourceView, (int Slot, int Users)>)typeof(GpuScene).GetField("textures", Hidden)!.GetValue(scene)!;
        var accepted = new Dictionary<(Shader, VertexType), bool>();
        var drawn = new SortedDictionary<ShaderFamily, int>();
        var left = new SortedSet<string>();
        var known = TestMaterials.Shaders.SelectMany(pair => pair.Value).ToHashSet();
        shaders.Trees.WindTimer = shaders.TreesLod.WindTimer = 5.5f;

        foreach (var file in known.Append(TestModels.Hair).Append(12345u))
        {
            for (byte bucket = 0; bucket < 9; bucket++)
            {
                foreach (var geometry in geometries)
                {
                    geometry.DrawableGeom!.Shader = new grcInstanceData { FileName = file, DrawBucket = bucket };
                    geometry.isHair = file == TestModels.Hair;
                    TestMaterials.Change(geometry, random, textures);
                }
                renderable.HasTransforms = model.UseTransform = random.Next(2) == 0;
                model.Transform = Matrix.RotationZ(random.NextSingle()) * Matrix.Translation(random.NextSingle(), 1, 2);
                shaders.Basic.SpecularEnable = shaders.GlobalLights.SpecularEnabled = random.Next(3) > 0;
                shaders.Basic.RenderMode = shaders.Terrain.RenderMode = random.Next(3) > 0 ? WorldRenderMode.Default : (WorldRenderMode)random.Next(6);
                var inst = new Placed(renderable, new Vector3(1, 2, 3)) { Interior = random.Next(2) == 0, Tint = (uint)random.Next(9), Ambient = new Vector2(random.NextSingle(), 0.5f) }.GetInst(Vector3.Zero);

                scene.BeginFrame();
                var instance = scene.Submit(new YmapEntityDef(), inst)!;
                scene.Prepare();
                var family = ShaderRenderBucket.GetFamily(file, bucket);
                Shader? shader = family switch
                {
                    ShaderFamily.Basic or ShaderFamily.Cutout or ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass => shaders.Basic,
                    ShaderFamily.Terrain => shaders.Terrain,
                    ShaderFamily.Trees => shaders.Trees,
                    ShaderFamily.TreesLod => shaders.TreesLod,
                    _ => null,
                };
                shaders.Basic.DecalMode = family is ShaderFamily.Decal or ShaderFamily.Alpha or ShaderFamily.Glass;
                shader?.SetShader(context);
                shader?.SetEntityVars(context, ref inst);
                shader?.SetModelVars(context, model);
                foreach (var geometry in geometries)
                {
                    var type = geometry.VertexType;
                    var what = $"{family}, {file}, bucket {bucket}, {type}";
                    var expected = false;
                    if (shader != null && known.Contains(file))
                    {
                        if (!accepted.TryGetValue((shader, type), out expected))
                        {
                            expected = shader.SetInputLayout(context, type);
                            accepted.Add((shader, type), expected);
                        }
                        if (expected && skinned.Contains(type))
                        {
                            expected = false;
                            left.Add($"{shader.GetType().Name} {type}: skinned");
                        }
                    }
                    else if (shader != null)
                    {
                        left.Add($"unknown shader {file}, {family}");
                    }
                    else
                    {
                        left.Add($"family {family}");
                    }
                    Assert.True(expected == scene.TryDraw(instance, geometry), $"{what}: the GPU should {(expected ? "" : "not ")}draw it.");
                    if (!expected)
                    {
                        continue;
                    }
                    drawn[family] = drawn.GetValueOrDefault(family) + 1;
                    foreach (var slot in Enumerable.Range(0, 16))
                    {
                        context.PixelShader.SetShaderResource(slot, null);
                    }
                    context.VertexShader.SetShaderResource(0, null);
                    shader!.SetSceneVars(context, rig.Camera, null, shaders.GlobalLights); // forgets what it has bound
                    shader.SetGeomVars(context, geometry);
                    Compare(what, geometry, scene.MaterialConstants.Rows[geometry.GpuMesh!.Slot], scene.EntityDraws.Rows[instance.Slot], shader);
                }
                scene.Release(instance.Model);
            }
            rig.Present();
        }
        output.WriteLine(string.Join(", ", drawn));
        output.WriteLine(string.Join(Environment.NewLine, left));
        Assert.Equal(8, drawn.Count);
        Assert.Equal(0, context.Textures.Used);

        void Compare(string what, RenderableGeometry geometry, MaterialConstants row, EntityDrawRow entity, Shader shader)
        {
            // as in GpuDraw.hlsli
            var tint = row.TintHeight > 0 ? ((entity.Tint & 0x7FFFFFFF) + 0.5f) / row.TintHeight : 0;
            var interior = entity.Tint >> 31;
            void Same<T>(T expected, T actual, string part) where T : unmanaged
            {
                var (a, b) = (Bytes(expected), Bytes(actual));
                for (var i = 0; i < a.Length; i += 4)
                {
                    Assert.True(a.AsSpan(i, 4).SequenceEqual(b.AsSpan(i, 4)), $"{what}: {typeof(T).Name}, byte {i} of the {part} is {BitConverter.ToSingle(b, i)} and not {BitConverter.ToSingle(a, i)}.");
                }
            }

            switch (shader)
            {
                case BasicShader:
                {
                    var pixels = Vars<BasicShaderPSGeomVars>(shader, "PSGeomVars");
                    var vertices = Vars<BasicShaderVSGeomVars>(shader, "VSGeomVars");
                    Assert.Equal(1, row.Basic.InteriorFlags.X);
                    row.Basic.InteriorFlags.X *= interior;
                    if (vertices.EnableTint != 0 || pixels.EnableTint != 0)
                    {
                        row.Basic.TintPaletteParams.X = tint;
                        row.BasicVertex.TintYVal = tint;
                    }
                    else // nobody reads it, and the old path leaves what was there
                    {
                        pixels.TintPaletteParams.X = vertices.TintYVal = 0;
                    }
                    Same(pixels, row.Basic, "pixel shader");
                    Same(vertices, row.BasicVertex, "vertex shader");
                    Assert.Equal(geometry.IsFragment, row.TintWraps != 0);
                    break;
                }
                case TerrainShader:
                {
                    var vertices = Vars<TerrainShaderVSGeomVars>(shader, "VSGeomVars");
                    if (vertices.EnableTint != 0)
                    {
                        row.TerrainVertex.TintYVal = tint;
                    }
                    else
                    {
                        vertices.TintYVal = 0;
                    }
                    Same(Vars<TerrainShaderPSGeomVars>(shader, "PSGeomVars"), row.Terrain, "pixel shader");
                    Same(vertices, row.TerrainVertex, "vertex shader");
                    Assert.Equal(1u, row.TintWraps);
                    break;
                }
                case TreeShader:
                {
                    var wind = Vars<TreeShaderVSWindVars>(shader, "VSWindVars");
                    Same(Vars<BasicShaderPSGeomVars>(shader, "PSGeomVars"), row.Basic, "pixel shader");
                    Same(Vars<TreeShaderVSGeomVars>(shader, "VSGeomVars"), row.TreeVertex, "vertex shader");
                    Same(wind.umGlobalParams, row.TreeGlobalParams, "wind");
                    Same(wind.WindGlobalParams, row.TreeWindParams, "wind");
                    break;
                }
                default:
                {
                    var wind = Vars<TreesLodShaderVSWindVars>(shader, "VSWindVars");
                    Same(Vars<TreesLodShaderPSEntityVars>(shader, "PSEntityVars"), row.TreesLod, "pixel shader");
                    Same(Vars<TreesLodShaderVSGeometryVars>(shader, "VSGeomVars"), row.TreesLodVertex, "vertex shader");
                    Same(wind.umGlobalParams, row.TreesLodGlobalParams, "wind");
                    Same(wind.WindGlobalParams, row.TreesLodWindParams, "wind");
                    break;
                }
            }
            Assert.Equal(model.UseTransform, row.Vertex.HasFlag(VertexFlags.Transform));
            if (model.UseTransform)
            {
                Same(Matrix.Transpose(model.Transform), row.Transform, "transform");
            }
            uint GetSlot(ShaderResourceViewCore? core) => core == null ? 0 : (uint)slots.Single(pair => pair.Key.ViewCore == core).Value.Slot;
            for (var i = 0; i < GeometryTextures.PixelSlots; i++)
            {
                Assert.True(GetSlot(context.PixelShader.Resources[i]) == row.PixelTextures[i], $"{what}: texture {i} is {row.PixelTextures[i]}.");
            }
            Assert.Equal(GetSlot(context.VertexShader.Resources[0]), row.TintTexture);
        }
    }

    [Fact]
    public void TheRowsLieWhereTheShadersLookForThem()
    {
        Assert.Equal(512, Marshal.SizeOf<MaterialConstants>());
        Assert.Equal(80, Marshal.SizeOf<EntityDrawRow>());
        Assert.Equal(IndirectCommands.MaterialDrawStride, 43 * sizeof(uint));
        // The constants of the pixel shaders end before the numbers of the textures, and nothing of a vertex shader overlaps.
        Assert.InRange(Marshal.SizeOf<BasicShaderPSGeomVars>(), 16, 240);
        Assert.InRange(Marshal.SizeOf<TerrainShaderPSGeomVars>(), 16, 240);
        Assert.InRange(Marshal.SizeOf<TreesLodShaderPSEntityVars>(), 16, 240);
        Assert.InRange(384 + Marshal.SizeOf<BasicShaderVSGeomVars>(), 400, 512);
        Assert.InRange(384 + Marshal.SizeOf<TerrainShaderVSGeomVars>(), 400, 512);
        Assert.InRange(384 + Marshal.SizeOf<TreeShaderVSGeomVars>(), 400, 448);
        Assert.InRange(384 + Marshal.SizeOf<TreesLodShaderVSGeometryVars>(), 400, 464);
    }
}
