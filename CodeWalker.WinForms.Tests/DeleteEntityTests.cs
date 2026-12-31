using System.Reflection;
using System.Runtime.CompilerServices;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class DeleteEntityTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The render thread may be walking over the entities of the interior.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingInsideOfAnInteriorWaitsForTheFrame(bool inSet)
    {
        // Avoid starting DirectX or loading GTA files.
        var renderer = (Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Renderer));
        typeof(Renderer).GetField("rendersyncroot", Hidden)!.SetValue(renderer, new Lock());
        var form = (WorldForm)RuntimeHelpers.GetUninitializedObject(typeof(WorldForm));
        typeof(WorldForm).GetFields(Hidden).Single(field => field.FieldType == typeof(Renderer)).SetValue(form, renderer);

        var owner = new YmapEntityDef { IsMlo = true };
        var instance = owner.MloInstance = new MloInstanceData(owner, null) { Entities = [] };
        var set = new MloInstanceEntitySet(new MCMloEntitySet(), instance);
        instance.EntitySets = [set];
        var entity = new YmapEntityDef { MloParent = owner, MloEntitySet = inSet ? set : null };
        instance.AddEntity(entity);
        int Count() => instance.Entities.Length + set.Entities.Count;

        var delete = typeof(WorldForm).GetMethod("DeleteEntity", Hidden)!;
        var thread = new Thread(() => delete.Invoke(form, [entity]));
        lock (renderer.RenderSyncRoot)
        {
            thread.Start();
            Assert.False(thread.Join(300));
            Assert.Equal(1, Count());
        }
        Assert.True(thread.Join(10000));
        Assert.Equal(0, Count());
    }
}
