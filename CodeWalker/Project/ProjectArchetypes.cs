using System.Collections.Generic;
using CodeWalker.GameFiles;

namespace CodeWalker.Project
{
    /// <summary>
    /// Gives the entities on the map the archetypes of the project. Only looks at the entities of a ymap when that is new in
    /// the view, when its entities have changed, or when other archetypes are known than before.
    /// </summary>
    internal sealed class ProjectArchetypes(GameFileCache files)
    {
        private sealed class SeenMap
        {
            public YmapEntityDef[]? Entities;
            public int Changes;
            public int Version;
            public int LastFrame;
        }

        private readonly Dictionary<YmapFile, SeenMap> seen = new();
        private readonly List<YmapFile> gone = new();
        private int frame;

        /// <summary>For tests: how many entities were looked at so far.</summary>
        public long Looked { get; private set; }

        /// <summary>Forgets what was seen, so that it is looked at again and not kept alive.</summary>
        public void Clear()
        {
            seen.Clear();
        }

        /// <summary>Has to be called with all ymaps that are in the view.</summary>
        public void Update(IReadOnlyCollection<YmapFile> ymaps)
        {
            frame++;
            foreach (var ymap in ymaps)
            {
                Update(ymap);
            }
            if (seen.Count > ymaps.Count)
            {
                gone.Clear();
                foreach (var (ymap, map) in seen)
                {
                    if (map.LastFrame != frame)
                    {
                        gone.Add(ymap);
                    }
                }
                foreach (var ymap in gone)
                {
                    seen.Remove(ymap);
                }
                gone.Clear();
            }
        }

        private void Update(YmapFile ymap)
        {
            //other threads can change this at any time, so it has to be read before the entities are
            var version = files.ArchetypesVersion;
            var changes = ymap.ArchetypeChanges;
            var entities = ymap.AllEntities;
            if (!seen.TryGetValue(ymap, out var map))
            {
                map = new SeenMap();
                seen.Add(ymap, map);
            }
            else if ((map.Entities == entities) && (map.Changes == changes) && (map.Version == version))
            {
                map.LastFrame = frame;
                return;
            }
            foreach (var ent in entities ?? [])
            {
                Looked++;
                var arch = files.GetArchetype(ent._CEntityDef.archetypeName);
                if ((arch != null) && (ent.Archetype != arch))
                {
                    ent.SetArchetype(arch); //swap archetype to project one...
                    changes++; //which is counted there as well
                    if (ent.IsMlo)
                    {
                        ent.MloInstance?.InitYmapEntityArchetypes(files);
                    }
                }
            }
            (map.Entities, map.Changes, map.Version, map.LastFrame) = (entities, changes, version, frame);
        }
    }
}
