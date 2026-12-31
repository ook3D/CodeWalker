using System.Reflection;
using System.Reflection.Emit;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>
/// The GPU scene makes the rows of a geometry again only if something was reported or found to be different. These read
/// the code of the program, so that nobody has to remember that.
/// </summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuChangeTests
{
    private const BindingFlags Everything = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<int, OpCode> opcodes = typeof(OpCodes).GetFields().Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => (int)(ushort)code.Value);

    /// <summary>What a method does with fields, methods and arrays.</summary>
    private static List<(OpCode Code, MemberInfo? Member)> Read(MethodBase method)
    {
        var result = new List<(OpCode, MemberInfo?)>();
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } code)
        {
            return result;
        }
        var typeArguments = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        var methodArguments = method is { IsConstructor: false, IsGenericMethod: true } ? method.GetGenericArguments() : null;
        for (var i = 0; i < code.Length;)
        {
            var value = (int)code[i++];
            if (value == 0xFE)
            {
                value = 0xFE00 | code[i++];
            }
            var opcode = opcodes[value];
            MemberInfo? member = null;
            switch (opcode.OperandType)
            {
                case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok:
                    member = method.Module.ResolveMember(BitConverter.ToInt32(code, i), typeArguments, methodArguments);
                    i += 4;
                    break;
                case OperandType.InlineSwitch:
                    i += 4 + 4 * BitConverter.ToInt32(code, i);
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    i++;
                    break;
                case OperandType.InlineVar:
                    i += 2;
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    i += 8;
                    break;
                default:
                    i += 4;
                    break;
            }
            result.Add((opcode, member));
        }
        return result;
    }

    private static string Name(MemberInfo member) => member.Name.StartsWith("get_") || member.Name.StartsWith("set_") ? member.Name[4..] : member.Name;

    [Fact]
    public void WhoeverWritesToAGeometryReportsIt()
    {
        // Not looked at by the scene, or compared by it, or what makes a model special.
        string[] free = ["changes", nameof(RenderableGeometry.OnGpu), nameof(RenderableGeometry.GpuMesh), nameof(RenderableGeometry.Owner), nameof(RenderableGeometry.BoneTransforms), nameof(RenderableGeometry.ClipMapEntryUV)];
        var writers = new List<string>();
        var forgetful = new List<string>();
        foreach (var method in typeof(RenderableGeometry).Assembly.GetTypes().SelectMany(type => type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything))))
        {
            if (method.DeclaringType == typeof(RenderableGeometry) && (method.IsConstructor || method.Name.StartsWith("set_")))
            {
                continue;
            }
            var code = Read(method);
            var written = code.Where(item => item.Member?.DeclaringType == typeof(RenderableGeometry) && !free.Contains(Name(item.Member))
                && (item.Code == OpCodes.Stfld || item.Code == OpCodes.Ldflda || item.Member.Name.StartsWith("set_"))).Select(item => Name(item.Member!)).ToList();
            if (code.Any(item => item.Member?.Name == nameof(RenderableGeometry.TextureParamHashes) && item.Code == OpCodes.Ldfld) && code.Any(item => item.Code == OpCodes.Stelem_I4))
            {
                written.Add("an element of " + nameof(RenderableGeometry.TextureParamHashes));
            }
            if (written.Count > 0)
            {
                var name = $"{method.DeclaringType}.{method.Name}: {string.Join(", ", written.Distinct())}";
                writers.Add(name);
                if (!code.Any(item => item.Member?.Name == nameof(RenderableGeometry.Changed)))
                {
                    forgetful.Add(name);
                }
            }
        }
        Assert.InRange(writers.Count, 6, 12); // so that the test is known to find any
        Assert.True(forgetful.Count == 0, "These have to call RenderableGeometry.Changed, or the world view does not show it: " + string.Join("; ", forgetful));
    }

    [Fact]
    public void NothingElseGoesIntoTheRowsOfAGeometry()
    {
        // What GpuScene.CheckSettings, HasChanged and GpuMesh.IsCurrent compare, with what never changes.
        string[] known =
        [
            "BasicShader.AlphaScale", "BasicShader.RenderMode", "BasicShader.RenderTextureSampler", "BasicShader.SpecularEnable",
            "Entry.Data", // of trees_lod2, which is made again in each frame
            "MetaHash.Hash", "MetaHash.op_Implicit",
            "PedMaterial.HairShaders", // never changes
            "RenderableCacheItem`1.IsLoaded", "RenderableCacheItem`1.Key", "RenderableTexture.ShaderResourceView",
            "RenderableTexture.Texture2D", // comes and goes with its view
            "TerrainShader.FlatNormal", // never changes
            "TerrainShader.RenderMode", "TerrainShader.RenderTextureSampler",
            "TextureBase.Height", "TextureBase.NameHash",
            "grcInstanceData.EntriesBlock", "grcInstanceData.FileName", "grcInstanceData.Name", "grcInstanceData.RenderBucket",
            "grcInstanceDataEntriesBlock.Entries", "grcInstanceDataEntriesBlock.NameHashes",
            "grmGeometryQB.Shader",
        ];
        var methods = new Queue<MethodBase>(new[] { typeof(BasicShader), typeof(TerrainShader), typeof(TreeShader), typeof(TreesLodShader), typeof(ShadowShader) }
            .SelectMany(type => type.GetMethods(Everything)).Where(method => method.Name is "GetGeomVars" or "GetTexture"));
        Assert.Equal(6, methods.Count);
        var seen = new HashSet<MethodBase>(methods);
        var used = new SortedSet<string>(StringComparer.Ordinal);
        while (methods.TryDequeue(out var method))
        {
            foreach (var (code, member) in Read(method))
            {
                if (member?.DeclaringType is not { } type || !type.FullName!.StartsWith("CodeWalker") || type == typeof(RenderableGeometry))
                {
                    continue;
                }
                if (member is MethodBase called && called.DeclaringType!.Assembly == typeof(RenderableGeometry).Assembly && !called.IsAbstract && !called.Name.StartsWith("get_"))
                {
                    if (seen.Add(called))
                    {
                        methods.Enqueue(called);
                    }
                }
                else if (code != OpCodes.Stfld && !type.IsEnum && !(type.IsValueType && type.Name.EndsWith("Vars")))
                {
                    used.Add($"{type.Name}.{Name(member)}");
                }
            }
        }
        Assert.Equal(string.Join("\n", known), string.Join("\n", used));
    }
}
