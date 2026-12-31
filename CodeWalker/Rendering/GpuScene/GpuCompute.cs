using System;
using CodeWalker.Rendering.Direct3D12;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// Runs compute shaders one after the other, each of which can read what those before it have written. Open it, run them,
    /// close it; nothing else can be recorded in between.
    /// </summary>
    internal sealed class GpuCompute(Device device)
    {
        private DeviceContext? context;
        private D12.ID3D12GraphicsCommandList? list;

        public void Begin(DeviceContext context)
        {
            list = context.BeginExplicit(); // may submit, so constants have to be written after this
            list.SetComputeRootSignature(device.Indirect.ComputeRoot);
            this.context = context;
        }

        /// <summary>For draws in between. They can be followed by further shaders.</summary>
        public D12.ID3D12GraphicsCommandList List => list ?? throw new InvalidOperationException("Nothing was begun.");

        /// <summary>As <see cref="Begin"/>, for a list that somebody else has opened and closes.</summary>
        public void Continue(DeviceContext context, D12.ID3D12GraphicsCommandList list)
        {
            this.list = list;
            this.context = context;
            list.SetComputeRootSignature(device.Indirect.ComputeRoot);
        }

        /// <summary>Has to follow <see cref="Continue"/>.</summary>
        public void Pause()
        {
            (context, list) = (null, null);
        }

        public void End()
        {
            if (context != null)
            {
                context.EndExplicit();
                (context, list) = (null, null);
            }
        }

        /// <summary>Constants of all shaders from now on, at b1.</summary>
        public void SetFrame(ulong address)
        {
            list!.SetComputeRootConstantBufferView(IndirectCommands.FrameConstants, address);
        }

        /// <summary>Lets the shaders pick textures by their numbers.</summary>
        public void SetTextures()
        {
            list!.SetComputeRootDescriptorTable(IndirectCommands.ComputeTextures, context!.TextureTable);
        }

        /// <summary>A resource of the CPU, which has to be at a register that <see cref="Run"/> gets null for.</summary>
        public void SetResource(uint register, ulong address)
        {
            list!.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + register, address);
        }

        /// <summary>The same for a table that shaders write. It has to be in the state for that.</summary>
        /// <param name="offset">In bytes, of what is the first element for the shader.</param>
        public void SetWritten(uint register, Buffer buffer, int offset = 0)
        {
            list!.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + register, buffer.BufferCore.Address + (ulong)offset);
        }

        /// <param name="first">Two numbers at b0.</param>
        /// <param name="third">One at b2.</param>
        /// <param name="read">From t0 on. Nothing is bound for a null.</param>
        /// <param name="written">From u0 on.</param>
        public void Run(IndirectShader shader, int groups, uint first, uint second, uint third, ReadOnlySpan<Buffer?> read, ReadOnlySpan<Buffer?> written)
        {
            if (groups == 0)
            {
                return;
            }
            Start(shader, read, written);
            Dispatch(groups, first, second, third);
        }

        /// <summary>Everything of <see cref="Run"/> that comes before the numbers.</summary>
        public void Start(IndirectShader shader, ReadOnlySpan<Buffer?> read, ReadOnlySpan<Buffer?> written)
        {
            var pipeline = device.Indirect.GetCompute(shader);
            for (var i = 0; i < read.Length; i++)
            {
                if (read[i] is { } buffer)
                {
                    context!.RequireState(buffer, StateTracker.ShaderRead);
                    list!.SetComputeRootShaderResourceView(IndirectCommands.FirstResource + (uint)i, buffer.BufferCore.Address);
                }
            }
            for (var i = 0; i < written.Length; i++)
            {
                if (written[i] is { } buffer)
                {
                    context!.RequireState(buffer, D12.ResourceStates.UnorderedAccess);
                    list!.SetComputeRootUnorderedAccessView(IndirectCommands.FirstUnordered + (uint)i, buffer.BufferCore.Address);
                }
            }
            context!.States.Flush();
            list!.SetPipelineState(pipeline);
        }

        /// <summary>Runs the shader that was started. Several of these run at the same time, so none may read what another writes.</summary>
        public void Dispatch(int groups, uint first, uint second, uint third)
        {
            list!.SetComputeRoot32BitConstant(IndirectCommands.DrawConstants, first, 0);
            list.SetComputeRoot32BitConstant(IndirectCommands.DrawConstants, second, 1);
            list.SetComputeRoot32BitConstant(IndirectCommands.PassConstant, third, 0);
            list.Dispatch((uint)groups, 1, 1);
        }
    }

    /// <summary>Sums and sorts lists on the GPU whose length only the GPU knows.</summary>
    internal sealed class GpuSorter(Device device, GpuCompute compute) : IDisposable
    {
        /// <summary>Values that can be summed up.</summary>
        public const int MaximumValues = 65536;
        /// <summary>Keys that can be sorted.</summary>
        public const int MaximumKeys = MaximumValues / 16 * 256;

        private const int DigitBits = 4;

        private readonly IndirectShader scan = GpuScene.Load(ShaderKind.Compute, "GpuScanCS");
        private readonly IndirectShader count = GpuScene.Load(ShaderKind.Compute, "GpuSortCountCS");
        private readonly IndirectShader move = GpuScene.Load(ShaderKind.Compute, "GpuSortMoveCS");
        private Buffer? sums;
        private Buffer? digits;

        public long MemoryUse => (sums?.Description.SizeInBytes ?? 0L) + (digits?.Description.SizeInBytes ?? 0L);

        /// <summary>Replaces each value by the sum of those before it.</summary>
        public void Sum(Buffer values, int length)
        {
            if (length > MaximumValues)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }
            sums ??= GpuScene.CreateTable(device, 257, sizeof(uint));
            var groups = (length + 255) / 256;
            compute.Run(scan, groups, 0, (uint)length, 0, [], [values, sums]);
            compute.Run(scan, 1, 1, (uint)length, 0, [], [values, sums]);
            compute.Run(scan, groups, 2, (uint)length, 0, [], [values, sums]);
        }

        /// <summary>Sorts by some of the bits of the keys. What is equal there stays in the same order.</summary>
        /// <param name="keys">Has the sorted keys afterwards. May be exchanged with <paramref name="spare"/>.</param>
        /// <param name="counters">Says at <paramref name="place"/> how many keys there are.</param>
        /// <param name="maximum">How many there can be, and both lists have room for.</param>
        public void Sort(ref Buffer keys, ref Buffer spare, Buffer counters, int place, int maximum, int firstBit, int bits)
        {
            if (maximum > MaximumKeys)
            {
                throw new ArgumentOutOfRangeException(nameof(maximum));
            }
            var blocks = (maximum + 255) / 256;
            if (blocks == 0)
            {
                return;
            }
            if (digits == null || digits.Description.SizeInBytes < blocks * 16 * sizeof(uint))
            {
                digits?.Dispose();
                digits = null;
                digits = GpuScene.CreateTable(device, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(1024, blocks * 16)), sizeof(uint));
            }
            for (var bit = firstBit; bit < firstBit + bits; bit += DigitBits)
            {
                compute.Run(count, blocks, (uint)bit, (uint)blocks, (uint)place, [keys, counters], [digits]);
                Sum(digits, blocks * 16);
                compute.Run(move, blocks, (uint)bit, (uint)blocks, (uint)place, [keys, counters], [spare, digits]);
                (keys, spare) = (spare, keys);
            }
        }

        public void Dispose()
        {
            sums?.Dispose();
            digits?.Dispose();
        }
    }
}
