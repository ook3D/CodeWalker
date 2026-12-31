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

    /// <summary>
    /// The entities, archetypes and interiors of the world view report what happens to them, and the GPU keeps drawing what
    /// it was told last. The properties report it themselves, but not the fields, nor what is inside of a structure or array.
    /// </summary>
    [Fact]
    public void WhoeverWritesToAnEntityOrArchetypeReportsIt()
    {
        // What the scene and the choice look at, other than properties that report it.
        Dictionary<Type, string[]> watched = new()
        {
            [typeof(YmapEntityDef)] =
            [
                nameof(YmapEntityDef.BBMin), nameof(YmapEntityDef.BBMax), nameof(YmapEntityDef.BBCenter), nameof(YmapEntityDef.BBExtent),
                nameof(YmapEntityDef.BSCenter), nameof(YmapEntityDef.BSRadius), nameof(YmapEntityDef.LodDist), nameof(YmapEntityDef.ChildLodDist),
                nameof(YmapEntityDef.LightsBBCenter), nameof(YmapEntityDef.LightsBBExtent), nameof(YmapEntityDef._CEntityDef),
            ],
            [typeof(CEntityDef)] =
            [
                nameof(CEntityDef.flags), nameof(CEntityDef.lodLevel), nameof(CEntityDef.lodDist), nameof(CEntityDef.childLodDist), nameof(CEntityDef.numChildren),
                nameof(CEntityDef.tintValue), nameof(CEntityDef.ambientOcclusionMultiplier), nameof(CEntityDef.artificialAmbientOcclusion),
            ],
            [typeof(Archetype)] = [nameof(Archetype._BaseArchetypeDef)],
            [typeof(CBaseArchetypeDef)] = [nameof(CBaseArchetypeDef.flags), nameof(CBaseArchetypeDef.assetName)],
            // for the light in the rooms
            [typeof(MCMloRoomDef)] = [nameof(MCMloRoomDef._Data), nameof(MCMloRoomDef.AttachedObjects), nameof(MCMloRoomDef.Index), nameof(MCMloRoomDef.BBMin_CW), nameof(MCMloRoomDef.BBMax_CW)],
            [typeof(CMloRoomDef)] = [nameof(CMloRoomDef.bbMin), nameof(CMloRoomDef.bbMax), nameof(CMloRoomDef.blend), nameof(CMloRoomDef.timecycleName), nameof(CMloRoomDef.secondaryTimecycleName)],
            [typeof(MCMloPortalDef)] = [nameof(MCMloPortalDef._Data), nameof(MCMloPortalDef.AttachedObjects)],
            [typeof(CMloPortalDef)] = [nameof(CMloPortalDef.roomFrom), nameof(CMloPortalDef.roomTo)],
            [typeof(MCMloEntitySet)] = [nameof(MCMloEntitySet.Locations), nameof(MCMloEntitySet.Entities), nameof(MCMloEntitySet.ForceVisible)],
        };
        // Those work on something that no world view knows yet, or that is only used for asking, or leave the report to the caller.
        string[] free =
        [
            "MloArchetype.FixPortalIndexes", "MloArchetype.FixRoomIndexes", // only for RemoveEntity, which reports it
            "RenderLodManager.GetLevels", // has an entity of its own
            "ProjectForm.NewArchetype", "ProjectForm.NewArchetypesFromYdrs", // new ones
        ];
        var methods = new[] { typeof(YmapEntityDef).Assembly, typeof(Renderer).Assembly }.SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything)))
            .Select(method => (Method: method, Code: Read(method))).ToList();

        // What reports a change when it is called.
        Type[] reporters = [typeof(YmapEntityDef), typeof(Archetype), typeof(TimeArchetype), typeof(MloArchetype), typeof(MloInstanceData), typeof(MloInstanceEntitySet)];
        var reports = new HashSet<MemberInfo>();
        while (methods.Count(item => reporters.Contains(item.Method.DeclaringType) && !item.Method.IsConstructor
            && item.Code.Any(call => call.Member != null && (call.Member.Name == nameof(YmapEntityDef.NotifyChanged) || reports.Contains(call.Member)))
            && reports.Add(item.Method)) > 0)
        {
        }

        var writers = new List<string>();
        var forgetful = new List<string>();
        foreach (var (method, code) in methods)
        {
            // Nobody can know what is being constructed. A definition cannot report anything, so whoever writes to it has to.
            if (method.IsConstructor || watched.Keys.Any(type => type == method.DeclaringType && type != typeof(YmapEntityDef) && type != typeof(Archetype)))
            {
                continue;
            }
            var written = new SortedSet<string>(StringComparer.Ordinal);
            var last = -1;
            Type? holder = null;
            for (var i = 0; i < code.Count; i++)
            {
                var (operation, member) = code[i];
                if (operation == OpCodes.Ldflda)
                {
                    holder = member!.DeclaringType;
                }
                if (member?.DeclaringType is not { } type || !watched.TryGetValue(type, out var names) || !names.Contains(Name(member))
                    || !(operation == OpCodes.Stfld || (member is MethodBase && member.Name.StartsWith("set_"))))
                {
                    continue;
                }
                if (!type.IsValueType || (holder != null && watched.ContainsKey(holder)))
                {
                    written.Add($"{type.Name}.{Name(member)}");
                    last = i;
                }
            }
            if (written.Count == 0)
            {
                continue;
            }
            writers.Add($"{method.DeclaringType!.Name}.{method.Name}");
            if (!free.Contains(writers[^1]) && !code.Skip(last).Any(call => call.Member != null && (call.Member.Name == nameof(YmapEntityDef.NotifyChanged) || reports.Contains(call.Member))))
            {
                forgetful.Add($"{writers[^1]}: {string.Join(", ", written)}");
            }
        }
        Assert.True(forgetful.Count == 0, "These have to call NotifyChanged, or the world view does not show it:\n" + string.Join("\n", forgetful));
        Assert.InRange(writers.Count, 20, 80); // so that the test is known to find any
        Assert.Equal([], free.Except(writers));
    }

    /// <summary>
    /// The frame walks over the lists of entities, so an editor that changes one has to wait until it is drawn. Without a world
    /// view there is nothing to wait for, so it is enough if a method has one call that does.
    /// </summary>
    [Fact]
    public void WhoeverChangesAListOfEntitiesWaitsForTheFrame()
    {
        (Type Type, string[] Names)[] changes =
        [
            (typeof(YmapFile), [nameof(YmapFile.AddEntity), nameof(YmapFile.RemoveEntity)]),
            (typeof(MloInstanceData), [nameof(MloInstanceData.AddEntity), nameof(MloInstanceData.DeleteEntity), nameof(MloInstanceData.AddEntitySet), nameof(MloInstanceData.DeleteEntitySet), "set_Entities", "set_EntitySets"]),
            (typeof(MloInstanceEntitySet), [nameof(MloInstanceEntitySet.AddEntity), nameof(MloInstanceEntitySet.DeleteEntity), "set_Entities"]),
            (typeof(MloArchetype), [nameof(MloArchetype.AddEntity), nameof(MloArchetype.RemoveEntity), nameof(MloArchetype.AddEntitySet), nameof(MloArchetype.RemoveEntitySet)]),
        ];
        var callers = new SortedSet<string>(StringComparer.Ordinal);
        var waiting = new HashSet<string>();
        foreach (var method in typeof(Renderer).Assembly.GetTypes().SelectMany(type => type.GetMethods(Everything)))
        {
            var (asked, locked) = (false, false);
            foreach (var (_, member) in Read(method))
            {
                if (member is not MethodBase { DeclaringType: { } type } called)
                {
                    continue;
                }
                if (called.Name == "get_RenderSyncRoot")
                {
                    asked = true;
                }
                else if (type == typeof(Lock) && called.Name == nameof(Lock.EnterScope))
                {
                    (asked, locked) = (false, asked);
                }
                else if (type == typeof(Lock.Scope))
                {
                    locked = false;
                }
                else if (changes.Any(change => change.Type == type && change.Names.Contains(called.Name)))
                {
                    var name = $"{method.DeclaringType!.Name}.{method.Name}: {type.Name}.{called.Name}";
                    callers.Add(name);
                    if (locked)
                    {
                        waiting.Add(name);
                    }
                }
            }
        }
        Assert.InRange(callers.Count, 10, 40); // so that the test is known to find any
        Assert.True(callers.All(waiting.Contains), "These have to take RenderSyncRoot:\n" + string.Join("\n", callers.Except(waiting)));
    }

    /// <summary>An open project only looks again at the archetypes of a map if one of these was counted there.</summary>
    [Fact]
    public void OnlyTheEntityItselfChangesItsArchetypeName()
    {
        var writers = new List<string>();
        foreach (var method in new[] { typeof(YmapEntityDef).Assembly, typeof(Renderer).Assembly }.SelectMany(assembly => assembly.GetTypes()).SelectMany(type => type.GetMethods(Everything)))
        {
            Type? holder = null;
            foreach (var (operation, member) in Read(method))
            {
                if (operation == OpCodes.Ldflda)
                {
                    holder = member!.DeclaringType;
                }
                if ((operation == OpCodes.Stfld && member!.DeclaringType == typeof(YmapEntityDef) && member.Name == nameof(YmapEntityDef._CEntityDef))
                    || (holder == typeof(YmapEntityDef) && member?.DeclaringType == typeof(CEntityDef) && Name(member) == nameof(CEntityDef.archetypeName) && (operation == OpCodes.Stfld || member.Name.StartsWith("set_"))))
                {
                    writers.Add($"{method.DeclaringType!.Name}.{method.Name}");
                }
            }
        }
        Assert.Equal(["YmapEntityDef.SetArchetypeName", "YmapEntityDef.set_CEntityDef"], writers.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void NothingElseGoesIntoTheRowsOfAGeometry()
    {
        // What GpuScene.CheckSettings, HasChanged and GpuMesh.IsCurrent compare, with what never changes.
        string[] known =
        [
            "BasicShader.AlphaScale", "BasicShader.RenderMode", "BasicShader.RenderTextureSampler", "BasicShader.SpecularEnable",
            "Entry.Data", // of trees_lod2, which is looked at in each frame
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
