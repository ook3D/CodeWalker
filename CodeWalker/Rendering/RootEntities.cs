using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using CodeWalker.GameFiles;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// The entities at the top of the LOD hierarchy, in the order in which they are drawn. A new one takes the place that was
    /// left last, or the end if there is none. Unlike in a dictionary, whose entries are ordered like that as well, the one
    /// before a place can be found.
    /// </summary>
    public sealed class RootEntities : IEnumerable<YmapEntityDef>
    {
        private readonly Dictionary<YmapEntityDef, int> places = [];
        private readonly Stack<int> left = [];
        private YmapEntityDef?[] entities = new YmapEntityDef?[64];
        private ulong[] taken = new ulong[1];
        private int end;

        public int Count => places.Count;

        public bool Contains(YmapEntityDef entity) => places.ContainsKey(entity);

        public void Add(YmapEntityDef entity)
        {
            if (places.ContainsKey(entity))
            {
                return;
            }
            if (!left.TryPop(out var place))
            {
                place = end++;
                if (place == entities.Length)
                {
                    Array.Resize(ref entities, entities.Length * 2);
                    Array.Resize(ref taken, taken.Length * 2);
                }
            }
            places.Add(entity, place);
            entities[place] = entity;
            taken[place >> 6] |= 1UL << (place & 63);
        }

        public bool Remove(YmapEntityDef entity)
        {
            if (!places.Remove(entity, out var place))
            {
                return false;
            }
            entities[place] = null;
            taken[place >> 6] &= ~(1UL << (place & 63));
            left.Push(place);
            return true;
        }

        public void Clear()
        {
            places.Clear();
            left.Clear();
            Array.Clear(entities);
            Array.Clear(taken);
            end = 0;
        }

        /// <summary>Sorts entities that are in here by their order.</summary>
        internal void Sort(List<YmapEntityDef> some)
        {
            some.Sort((a, b) => places[a].CompareTo(places[b]));
        }

        /// <summary>The entity that comes right before another one, or null if that is the first.</summary>
        public YmapEntityDef? GetPrevious(YmapEntityDef entity)
        {
            var place = places[entity];
            var word = place >> 6;
            var bits = taken[word] & ((1UL << (place & 63)) - 1);
            while (bits == 0)
            {
                if (--word < 0)
                {
                    return null;
                }
                bits = taken[word];
            }
            return entities[(word << 6) + 63 - BitOperations.LeadingZeroCount(bits)];
        }

        public IEnumerator<YmapEntityDef> GetEnumerator()
        {
            for (var i = 0; i < end; i++)
            {
                if (entities[i] is { } entity)
                {
                    yield return entity;
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
