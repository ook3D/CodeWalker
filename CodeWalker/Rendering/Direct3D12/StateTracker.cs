using System;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    internal readonly struct SubresourceRange(int firstMip, int mipCount, int firstSlice, int sliceCount, int firstPlane, int planeCount)
    {
        public readonly int FirstMip = firstMip;
        public readonly int MipCount = mipCount;
        public readonly int FirstSlice = firstSlice;
        public readonly int SliceCount = sliceCount;
        public readonly int FirstPlane = firstPlane;
        public readonly int PlaneCount = planeCount;

        public bool Overlaps(in SubresourceRange other)
        {
            return FirstMip < other.FirstMip + other.MipCount && other.FirstMip < FirstMip + MipCount
                && FirstSlice < other.FirstSlice + other.SliceCount && other.FirstSlice < FirstSlice + SliceCount
                && FirstPlane < other.FirstPlane + other.PlaneCount && other.FirstPlane < FirstPlane + PlaneCount;
        }
    }

    /// <summary>
    /// Knows the state every resource is in at the current point of the command list, and collects the barriers the
    /// next command needs so that they are recorded with one call.
    /// </summary>
    internal sealed class StateTracker
    {
        public const D12.ResourceStates ShaderRead = D12.ResourceStates.PixelShaderResource | D12.ResourceStates.NonPixelShaderResource;
        private const D12.ResourceStates ReadStates = ShaderRead | D12.ResourceStates.DepthRead | D12.ResourceStates.CopySource | D12.ResourceStates.ResolveSource
            | D12.ResourceStates.IndirectArgument;
        private const uint AllSubresources = uint.MaxValue;

        private readonly D12.ID3D12GraphicsCommandList commands;
        private D12.ResourceBarrier[] pending = new D12.ResourceBarrier[64];
        private int count;

        internal StateTracker(D12.ID3D12GraphicsCommandList commands)
        {
            this.commands = commands;
        }

        /// <summary>Goes up with every barrier. Unchanged means that what was checked before still holds.</summary>
        public long Version { get; private set; }

        public int PendingCount => count;

        /// <summary>Calls that recorded barriers so far.</summary>
        public long Batches { get; private set; }

        public void Require(ResourceCore resource, D12.ResourceStates wanted)
        {
            if (resource.SubresourceStates == null)
            {
                var current = resource.State;
                if (Satisfies(current, wanted))
                {
                    return;
                }
                var next = Combine(current, wanted);
                StartResource(resource);
                Add(resource, current, next, AllSubresources);
                resource.State = next;
                return;
            }
            StartResource(resource);
            var states = resource.SubresourceStates;
            for (var i = 0; i < states.Length; i++)
            {
                RequireOne(resource, states, i, wanted);
            }
            Unify(resource, states);
        }

        public void Require(TextureCore texture, in SubresourceRange range, D12.ResourceStates wanted)
        {
            var mips = texture.Description.MipLevels;
            var slices = texture.Description.ArraySize;
            if (range.MipCount * range.SliceCount * range.PlaneCount == texture.SubresourceCount)
            {
                Require(texture, wanted);
                return;
            }
            var states = texture.SubresourceStates;
            if (states == null)
            {
                if (Satisfies(texture.State, wanted))
                {
                    return;
                }
                states = new D12.ResourceStates[texture.SubresourceCount];
                Array.Fill(states, texture.State);
                texture.SubresourceStates = states;
            }
            StartResource(texture);
            for (var plane = range.FirstPlane; plane < range.FirstPlane + range.PlaneCount; plane++)
            {
                for (var slice = range.FirstSlice; slice < range.FirstSlice + range.SliceCount; slice++)
                {
                    for (var mip = range.FirstMip; mip < range.FirstMip + range.MipCount; mip++)
                    {
                        RequireOne(texture, states, mip + (slice + plane * slices) * mips, wanted);
                    }
                }
            }
            Unify(texture, states);
        }

        // One call may not move a resource twice, so a second transition before the next command goes into a call of its own.
        private void StartResource(ResourceCore resource)
        {
            if (resource.BarrierBatch == Batches)
            {
                Flush();
            }
        }

        /// <summary>For code outside the layer, which names the state itself, so no other read state may be left in it.</summary>
        public void RequireExactly(ResourceCore resource, D12.ResourceStates wanted)
        {
            if (resource.SubresourceStates is { } states)
            {
                StartResource(resource);
                for (var i = 0; i < states.Length; i++)
                {
                    if (states[i] != wanted)
                    {
                        Add(resource, states[i], wanted, (uint)i);
                    }
                }
                resource.SubresourceStates = null;
            }
            else if (resource.State != wanted)
            {
                StartResource(resource);
                Add(resource, resource.State, wanted, AllSubresources);
            }
            resource.State = wanted;
        }

        /// <summary>Makes the next unordered access wait for the writes of the previous one.</summary>
        public void RequireUnordered(ResourceCore resource)
        {
            if (resource.SubresourceStates == null && resource.State == D12.ResourceStates.UnorderedAccess)
            {
                if (resource.UnorderedWrites)
                {
                    Append(new D12.ResourceBarrier(new D12.ResourceUnorderedAccessViewBarrier(resource.Native)));
                }
            }
            else
            {
                Require(resource, D12.ResourceStates.UnorderedAccess);
            }
            resource.UnorderedWrites = true;
        }

        public void Flush()
        {
            if (count > 0)
            {
                commands.ResourceBarrier((uint)count, pending);
                count = 0;
                Batches++;
            }
        }

        private void RequireOne(ResourceCore resource, D12.ResourceStates[] states, int index, D12.ResourceStates wanted)
        {
            var current = states[index];
            if (!Satisfies(current, wanted))
            {
                var next = Combine(current, wanted);
                Add(resource, current, next, (uint)index);
                states[index] = next;
            }
        }

        private static void Unify(ResourceCore resource, D12.ResourceStates[] states)
        {
            for (var i = 1; i < states.Length; i++)
            {
                if (states[i] != states[0])
                {
                    return;
                }
            }
            resource.State = states[0];
            resource.SubresourceStates = null;
        }

        private static bool Satisfies(D12.ResourceStates current, D12.ResourceStates wanted)
        {
            return current == wanted || ((wanted & ~ReadStates) == 0 && wanted != 0 && (current & wanted) == wanted);
        }

        // Read states add up, so a target that is sampled and copied from does not go back and forth between the two.
        private static D12.ResourceStates Combine(D12.ResourceStates current, D12.ResourceStates wanted)
        {
            return (wanted & ~ReadStates) == 0 && (current & ~ReadStates) == 0 && wanted != 0 ? current | wanted : wanted;
        }

        private void Add(ResourceCore resource, D12.ResourceStates before, D12.ResourceStates after, uint subresource)
        {
            resource.UnorderedWrites = false;
            resource.BarrierBatch = Batches;
            Append(new D12.ResourceBarrier(new D12.ResourceTransitionBarrier(resource.Native, before, after, subresource)));
        }

        private void Append(in D12.ResourceBarrier barrier)
        {
            if (count == pending.Length)
            {
                Array.Resize(ref pending, count * 2);
            }
            pending[count++] = barrier;
            Version++;
        }
    }
}
