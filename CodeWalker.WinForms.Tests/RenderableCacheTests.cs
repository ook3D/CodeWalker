using System.Diagnostics;
using System.Reflection;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class RenderableCacheTests
{
    [Fact]
    public void UnloadsAreSpreadAcrossFramesAndMemoryRemainsAccountedFor()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(1000, 10);
        for (int i = 0; i < 20; i++)
        {
            var item = cache.Get(i.ToString());
            item.LastUseTime = DateTime.UtcNow.AddMinutes(-1).ToBinary();
        }
        cache.LoadProc(null!, 20);
        cache.UnloadProc();
        Assert.Equal(200, cache.CacheUse);
        cache.RenderThreadSync(null!, 2, System.Diagnostics.Stopwatch.GetTimestamp() - 1);
        Assert.Equal(200, cache.CacheUse); // exhausted time budget leaves the queue intact
        for (int frame = 1; frame <= 10; frame++)
        {
            cache.RenderThreadSync(null!, 2);
            Assert.Equal(200 - frame * 20, cache.CacheUse);
            Assert.Equal(20 - frame * 2, cache.CurrentCacheCount);
        }
        Assert.Equal(0, cache.CurrentLoadedCount);
    }

    [Fact]
    public void ClearReleasesResourcesWaitingForBudgetedDisposal()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var item = cache.Get("drawable");
        cache.LoadProc(null!, 1);
        item.LastUseTime = DateTime.UtcNow.AddMinutes(-1).ToBinary();
        cache.UnloadProc();
        cache.RenderThreadSync(null!, 0);
        Assert.False(item.Disposed);
        cache.Clear();
        Assert.True(item.Disposed);
        Assert.Equal(0, cache.CacheUse);
        Assert.Equal(0, cache.CurrentCacheCount);
    }

    [Fact]
    public void FailedUploadIsCleanedUpAndCanBeRequestedAgain()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var failed = cache.Get("drawable");
        failed.Fail = true;
        cache.LoadProc(null!, 1);
        Assert.False(failed.IsLoaded);
        Assert.Equal(0, cache.CacheUse);

        cache.RenderThreadSync(null!);
        Assert.True(failed.Disposed);
        Assert.Equal(0, cache.CurrentCacheCount);
        var retry = cache.Get("drawable");
        Assert.NotSame(failed, retry);
        cache.LoadProc(null!, 1);
        Assert.True(retry.IsLoaded);
        Assert.Equal(10, cache.CacheUse);
        Assert.Equal(1, cache.CurrentLoadedCount);
        cache.Clear();
        Assert.True(retry.Disposed);
        Assert.Equal(0, cache.CacheUse);
    }

    [Fact]
    public void LostDeviceStopsLoadingInsteadOfFailingEverything()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var first = cache.Get("first");
        var second = cache.Get("second");
        first.Error = new DeviceLostException(0, "gone");
        cache.LoadProc(null!, 10);
        Assert.False(first.IsLoaded);
        Assert.False(second.IsLoaded);
        Assert.Equal(1, cache.QueueLength);
        cache.RenderThreadSync(null!);
        Assert.True(first.Disposed);
    }

    [Fact]
    public void NothingLoadsOnceTheDeviceIsDestroyed()
    {
        using var device = new Device(SharpDX.Direct3D.DriverType.Warp);
        var cache = new RenderableCache();
        cache.OnDeviceCreated(device);
        cache.GetRenderableTexture(new CodeWalker.GameFiles.Texture());
        Assert.Equal(1, cache.TotalQueueLength);
        cache.OnDeviceDestroyed();
        cache.GetRenderableTexture(new CodeWalker.GameFiles.Texture());
        Assert.False(cache.ContentThreadProc());
        Assert.Equal(1, cache.TotalQueueLength);
    }

    [Fact]
    public void ClearDisposesPartiallyLoadedItems()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var item = cache.Get("drawable");
        item.Fail = true;
        cache.LoadProc(null!, 1);
        cache.Clear();
        Assert.True(item.Disposed);
        Assert.Equal(0, cache.CurrentCacheCount);
        Assert.Equal(0, cache.CacheUse);
    }

    [Fact]
    public void ReturningCameraCancelsQueuedEvictionWithoutReupload()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var item = cache.Get("model");
        cache.LoadProc(null!, 1);
        item.LastUseTime = DateTime.UtcNow.AddMinutes(-1).ToBinary();
        cache.UnloadProc();
        Assert.Same(item, cache.Get("model"));
        cache.RenderThreadSync(null!, 1);
        Assert.True(item.IsLoaded);
        Assert.False(item.Disposed);
        Assert.Equal(10, cache.CacheUse);
        Assert.Equal(0, cache.QueueLength);
        cache.UnloadProc(); // content thread reclaims ownership of the retained item
        Assert.Equal(1, cache.CurrentLoadedCount);
        item.LastUseTime = DateTime.UtcNow.AddMinutes(-1).ToBinary();
        cache.UnloadProc();
        cache.RenderThreadSync(null!, 1);
        Assert.True(item.Disposed);
        Assert.Equal(0, cache.CacheUse);
    }

    [Fact]
    public void ClearReleasesCancelledEvictionsBeforeContentThreadResumes()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 10);
        var item = cache.Get("model");
        cache.LoadProc(null!, 1);
        item.LastUseTime = DateTime.UtcNow.AddMinutes(-1).ToBinary();
        cache.UnloadProc();
        cache.Get("model");
        cache.RenderThreadSync(null!, 1);
        cache.Clear();
        Assert.True(item.Disposed);
        Assert.Equal(0, cache.CacheUse);
        cache.UnloadProc();
        Assert.Equal(0, cache.CurrentLoadedCount);
    }

    [Fact]
    public void ItemTouchedOnEveryRotationSurvivesAtLowFrameRate()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 1);
        var item = cache.Get("model");
        cache.LoadProc(null!, 1);
        for (int frame = 0; frame < 100; frame++)
        {
            if (frame % 4 == 0)
            {
                Assert.Same(item, cache.Get("model"));
            }
            Frame(cache, 0.1);
        }
        Assert.False(item.Disposed);
        Assert.Equal(1, cache.CurrentLoadedCount);
    }

    [Fact]
    public void LongGapWithoutFramesDoesNotEvict()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 1);
        var item = cache.Get("model");
        cache.LoadProc(null!, 1);
        Frame(cache, 3600);
        Assert.False(item.Disposed);
        Assert.Equal(1, cache.CurrentLoadedCount);
    }

    [Fact]
    public void ItemNotTouchedForOverCacheTimeOfFramesIsEvicted()
    {
        var cache = new RenderableCacheLookup<string, TestItem>(100, 1);
        var item = cache.Get("model");
        cache.LoadProc(null!, 1);
        for (int frame = 0; frame < 9; frame++)
        {
            Frame(cache, 0.1);
        }
        Assert.False(item.Disposed);
        for (int frame = 0; frame < 3; frame++)
        {
            Frame(cache, 0.1);
        }
        Assert.True(item.Disposed);
        Assert.Equal(0, cache.CurrentCacheCount);
    }

    [Theory]
    [InlineData(0, 0.1, 0)]
    [InlineData(10, 0.25, 10)]
    [InlineData(2000, 1.0 / 600, 32)]
    [InlineData(1000, 0.01, 32)]
    public void PrefetchCountStaysSmallAtHighFrameRates(int count, double frameSeconds, int expected)
    {
        Assert.Equal(expected, Renderer.PrefetchRequestCount(count, frameSeconds, 1));
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.25)]
    public void PrefetchRotationStaysUnderCacheTimeAtLowFrameRates(double frameSeconds)
    {
        foreach (int count in new[] { 33, 300, 1000, 5000 })
        {
            int perFrame = Renderer.PrefetchRequestCount(count, frameSeconds, 1);
            int frames = (count + perFrame - 1) / perFrame;
            // whole frames, so the 0.4 target can be passed by less than one frame
            Assert.True(frames * frameSeconds < 0.4 + frameSeconds);
        }
    }

    [Fact]
    public void PrefetchCountIgnoresMissingCacheTime()
    {
        Assert.Equal(32, Renderer.PrefetchRequestCount(1000, 0.1, 0));
    }

    // One frame, with the given real time since the previous one.
    private static void Frame(RenderableCacheLookup<string, TestItem> cache, double seconds)
    {
        var stamp = cache.GetType().GetField("lastSyncStamp", BindingFlags.Instance | BindingFlags.NonPublic)!;
        stamp.SetValue(cache, Stopwatch.GetTimestamp() - (long)(seconds * Stopwatch.Frequency));
        cache.UnloadProc();
        cache.RenderThreadSync(null!);
    }

    public class TestItem : RenderableCacheItem<string>
    {
        public bool Fail;
        public Exception? Error;
        public bool Disposed;
        public override void Init(string key) { Key = key; DataSize = 10; }
        public override void Load(Device device)
        {
            if (Error != null)
            {
                throw Error;
            }
            if (Fail) throw new InvalidOperationException("Simulated upload failure");
            IsLoaded = true;
        }
        public override void Unload() { Disposed = true; IsLoaded = false; LoadQueued = false; }
    }
}
