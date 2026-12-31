using System.Runtime.InteropServices;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Direct3D12;
using Xunit;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;

namespace CodeWalker.WinForms.Tests.Direct3D12;

/// <summary>The sums and the sorting that the order of the draws depends on.</summary>
[Collection(Direct3D12Collection.Name)]
public sealed class GpuSortTests
{
    private static Buffer Create(TestDevice test, uint[] values)
    {
        var buffer = GpuScene.CreateTable(test.Device, values.Length, sizeof(uint));
        test.Context.UpdateRanges(buffer, MemoryMarshal.AsBytes(values.AsSpan()), [(0, values.Length * sizeof(uint))]);
        return buffer;
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void ValuesBecomeTheSumsBeforeThem(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var compute = new GpuCompute(test.Device);
        using var sorter = new GpuSorter(test.Device, compute);
        var random = new Random(5);
        foreach (var length in new[] { 1, 255, 256, 257, 4000, 65535, 65536 })
        {
            var values = Enumerable.Range(0, length + 10).Select(_ => (uint)random.Next(1000)).ToArray();
            using var buffer = Create(test, values);
            compute.Begin(test.Context);
            sorter.Sum(buffer, length);
            compute.End();
            var expected = values.ToArray(); // what comes after stays
            var sum = 0u;
            for (var i = 0; i < length; i++)
            {
                expected[i] = sum;
                sum += values[i];
            }
            Assert.Equal(expected, test.Read<uint>(buffer, length + 10));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => sorter.Sum(null!, 65537));
    }

    [Theory]
    [AdapterData(TestAdapter.Warp)]
    [AdapterData(TestAdapter.Nvidia)]
    [AdapterData(TestAdapter.Amd)]
    public void SortingKeepsTheOrderOfWhatIsEqual(TestAdapter adapter)
    {
        using var test = new TestDevice(adapter);
        var compute = new GpuCompute(test.Device);
        using var sorter = new GpuSorter(test.Device, compute);
        var random = new Random(6);
        // keys, room for them, and different values
        var cases = new List<(int Count, int Maximum, int Lists)>
        {
            (0, 1, 5), (1, 1, 5), (255, 300, 3), (256, 256, 4096), (257, 100_000, 4096), (5000, 5000, 1), (70_000, 70_000, 4096), (70_000, 90_000, 17),
            (900, 512, 100), // more than there is room for: nothing may be written further on
        };
        if (adapter != TestAdapter.Warp)
        {
            cases.Add((GpuSorter.MaximumKeys, GpuSorter.MaximumKeys, 4096));
        }
        foreach (var (count, maximum, lists) in cases)
        {
            var keys = Enumerable.Range(0, Math.Max(count, maximum)).Select(i => (uint)random.Next(lists) << 20 | (uint)i & 0xFFFFF).ToArray();
            var room = (maximum + 255) / 256 * 256;
            var rest = Enumerable.Repeat(0xABCDEFu, room + 64).ToArray();
            keys.AsSpan(0, Math.Min(keys.Length, room)).CopyTo(rest);
            var buffer = Create(test, rest);
            var spare = Create(test, rest);
            using var counters = Create(test, [7, (uint)count]);
            var bits = lists <= 1 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)lists - 1);
            compute.Begin(test.Context);
            sorter.Sort(ref buffer, ref spare, counters, 1, maximum, 20, bits);
            compute.End();
            var sorted = Math.Min(count, room);
            Assert.Equal(rest.Take(sorted).OrderBy(key => key >> 20), test.Read<uint>(buffer, sorted));
            Assert.Equal(rest.TakeLast(64), test.Read<uint>(buffer, room + 64).TakeLast(64));
            buffer.Dispose();
            spare.Dispose();
        }
    }
}
