using System.Reflection;
using System.Runtime.CompilerServices;
using CodeWalker.GameFiles;
using CodeWalker.Project;
using CodeWalker.World;
using SharpDX;
using Xunit;

namespace CodeWalker.WinForms.Tests;

/// <summary>An open project puts its archetypes on the map without looking at every entity in every frame.</summary>
public sealed class ProjectArchetypesTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static ProjectForm CreateForm(GameFileCache files)
    {
        var form = (ProjectForm)RuntimeHelpers.GetUninitializedObject(typeof(ProjectForm));
        GC.SuppressFinalize(form);
        typeof(ProjectForm).GetProperty(nameof(ProjectForm.GameFileCache))!.SetValue(form, files);
        typeof(ProjectForm).GetField("projectsyncroot", Hidden)!.SetValue(form, new object());
        typeof(ProjectForm).GetField("visiblemloentities", Hidden)!.SetValue(form, new Dictionary<uint, YmapEntityDef>());
        typeof(ProjectForm).GetField("renderitems", Hidden)!.SetValue(form, true);
        return form;
    }

    /// <summary>One of two equal worlds.</summary>
    private sealed class World
    {
        public readonly GameFileCache Files = new(1024 * 1024, 10, "", false, "", false, "");
        public readonly List<YmapFile> Maps = [];
        public readonly Dictionary<MetaHash, YmapFile> Active = [];
        public readonly List<YtypFile> Types = [];
        public readonly ProjectForm Form;
        /// <summary>The names of all archetypes that were ever made. Their order is the same in both worlds.</summary>
        public readonly Dictionary<Archetype, int> Numbers = [];

        public World()
        {
            Form = CreateForm(Files);
            // what the game has
            for (uint name = 1; name <= 12; name++)
            {
                ((Dictionary<uint, Archetype>)typeof(GameFileCache).GetField("archetypeDict", Hidden)!.GetValue(Files)!)[name] = Create(name);
            }
            typeof(GameFileCache).GetField("archetypesLoaded", Hidden)!.SetValue(Files, true);
        }

        public Archetype Create(uint name)
        {
            static MCEntityDef CreateInside(int name)
            {
                var definition = new CEntityDef { archetypeName = (uint)name, scaleXY = 1, scaleZ = 1, rotation = new Vector4(0, 0, 0, 1) };
                return new MCEntityDef(null!, ref definition);
            }
            Archetype archetype = name % 4 == 0 ? new MloArchetype { entities = [.. new[] { 1, 2, 3, 5 }.Select(CreateInside)] } : new Archetype();
            archetype.Hash = archetype._BaseArchetypeDef.name = name;
            Numbers.Add(archetype, Numbers.Count);
            return archetype;
        }

        public YmapEntityDef CreateEntity(YmapFile? map, uint name)
        {
            var definition = new CEntityDef { archetypeName = name, scaleXY = 1, scaleZ = 1, rotation = new Vector4(0, 0, 0, 1) };
            var entity = new YmapEntityDef(map, 0, ref definition);
            entity.SetArchetype(Files.GetArchetype(name));
            return entity;
        }

        public void Load(YmapFile map, Random random)
        {
            map.MloEntities = [];
            map.AllEntities = [.. Enumerable.Range(0, random.Next(30)).Select(_ => CreateEntity(map, (uint)random.Next(1, 16)))];
            map.InitYmapEntityArchetypes(Files);
        }

        public IEnumerable<YmapEntityDef> Entities => Maps.SelectMany(map => map.AllEntities);

        public Dictionary<uint, YmapEntityDef> VisibleMlos => (Dictionary<uint, YmapEntityDef>)typeof(ProjectForm).GetField("visiblemloentities", Hidden)!.GetValue(Form)!;

        public long Looked => (typeof(ProjectForm).GetField("projectarchetypes", Hidden)!.GetValue(Form) as ProjectArchetypes)?.Looked ?? 0;

        private int GetNumber(Archetype? archetype) => archetype == null ? -1 : Numbers[archetype];

        /// <summary>All that the project window has a say in.</summary>
        public string Describe()
        {
            var entities = Entities.ToList();
            return string.Join("\n", entities.Select(entity => $"{GetNumber(entity.Archetype)} {entity.IsMlo} {string.Join(" ", entity.MloInstance?.Entities.Select(inside => GetNumber(inside.Archetype)) ?? [])}"))
                + "\n" + string.Join(" ", VisibleMlos.Select(pair => $"{pair.Key}:{entities.IndexOf(pair.Value)}"));
        }

        /// <summary>As ProjectForm.GetVisibleYmaps did it before, for each entity in each frame.</summary>
        public void UpdateAsBefore()
        {
            if (Form.CurrentProjectFile is not { } project || project.YmapFiles.Count + project.YtypFiles.Count == 0)
            {
                return;
            }
            VisibleMlos.Clear();
            foreach (var ymap in Active.Values)
            {
                foreach (var ent in ymap.AllEntities)
                {
                    var arch = Files.GetArchetype(ent._CEntityDef.archetypeName);
                    if ((arch != null) && (ent.Archetype != arch))
                    {
                        ent.SetArchetype(arch);
                        if (ent.IsMlo)
                        {
                            ent.MloInstance?.InitYmapEntityArchetypes(Files);
                        }
                    }
                }
                foreach (var mloDef in ymap.MloEntities)
                {
                    if (mloDef.Archetype == null)
                    {
                        continue;
                    }
                    VisibleMlos[mloDef.Archetype._BaseArchetypeDef.name] = mloDef;
                }
            }
        }

        /// <summary>What a project, an editor or the streaming does.</summary>
        public void Edit(Random random)
        {
            var map = Maps[random.Next(Maps.Count)];
            var entity = map.AllEntities.Length == 0 ? null : map.AllEntities[random.Next(map.AllEntities.Length)];
            switch (random.Next(14))
            {
                case 0 or 1:
                    if (!Active.Remove(map._CMapData.name))
                    {
                        Active.Add(map._CMapData.name, map);
                    }
                    break;
                case 2:
                    Load(map, random); // again
                    break;
                case 3:
                    var added = CreateEntity(null, (uint)random.Next(1, 16));
                    if (random.Next(2) == 0)
                    {
                        added.Archetype = null; // nobody has looked it up yet
                    }
                    map.AddEntity(added);
                    break;
                case 4:
                    map.RemoveEntity(entity);
                    break;
                case 5:
                    entity?.SetArchetypeName((uint)random.Next(1, 16));
                    break;
                case 6:
                    entity?.SetArchetype(Numbers.Keys.ElementAt(random.Next(Numbers.Count)));
                    break;
                case 7:
                    if (entity != null) // as when a step is undone
                    {
                        entity.CEntityDef = entity.CEntityDef with { archetypeName = (uint)random.Next(1, 16) };
                    }
                    break;
                case 8 or 9:
                    var types = new YtypFile { AllArchetypes = [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Create((uint)random.Next(1, 16)))] };
                    Types.Add(types);
                    Array.ForEach(types.AllArchetypes, Files.AddProjectArchetype);
                    break;
                case 10:
                    if (Types.Count > 0)
                    {
                        var left = Types[random.Next(Types.Count)];
                        Types.Remove(left);
                        Array.ForEach(left.AllArchetypes, Files.RemoveProjectArchetype);
                    }
                    break;
                case 11:
                    if (random.Next(3) == 0)
                    {
                        Files.ClearProjectArchetypes();
                    }
                    break;
                case 12:
                    Form.CurrentProjectFile = Form.CurrentProjectFile != null && random.Next(3) == 0 ? null : new ProjectFile { YtypFiles = random.Next(4) == 0 ? [] : [new YtypFile()] };
                    break;
                case 13:
                    if (Types.Count > 0)
                    {
                        Types[0].AllArchetypes[0]._BaseArchetypeDef.name = (uint)random.Next(1, 16); // only the name in the file
                    }
                    break;
            }
        }
    }

    [Fact]
    public void DoesWhatALoopOverEverythingDid()
    {
        var swaps = 0;
        for (var seed = 1; seed <= 8; seed++)
        {
            var random = new Random(seed);
            World[] worlds = [new(), new()];
            void Both(Action<World, Random> action)
            {
                var same = random.Next();
                Array.ForEach(worlds, world => action(world, new Random(same)));
            }
            Both((world, same) =>
            {
                for (uint name = 1; name <= 10; name++)
                {
                    var map = new YmapFile { Loaded = true, _CMapData = new CMapData { name = name } };
                    world.Load(map, same);
                    world.Maps.Add(map);
                    world.Active.Add(name, map);
                }
                world.Form.CurrentProjectFile = new ProjectFile { YtypFiles = [new YtypFile()] };
            });
            for (var frame = 0; frame < 400; frame++)
            {
                for (var i = random.Next(4); i > 0; i--)
                {
                    Both((world, same) => world.Edit(same));
                }
                var before = worlds[1].Describe();
                worlds[0].Form.GetVisibleYmaps(null!, worlds[0].Active);
                worlds[1].UpdateAsBefore();
                var expected = worlds[1].Describe();
                Assert.Equal(expected, worlds[0].Describe());
                swaps += before != expected ? 1 : 0;
            }
        }
        Assert.True(swaps > 400, $"{swaps}");
    }

    [Fact]
    public void OnlyLooksAtWhatHasChanged()
    {
        var world = new World();
        var random = new Random(1);
        for (uint name = 1; name <= 20; name++)
        {
            var map = new YmapFile { Loaded = true, _CMapData = new CMapData { name = name } };
            map.AllEntities = [.. Enumerable.Range(0, 100).Select(_ => world.CreateEntity(map, (uint)random.Next(1, 12)))];
            world.Maps.Add(map);
            world.Active.Add(name, map);
        }
        world.Form.CurrentProjectFile = new ProjectFile { YtypFiles = [new YtypFile()] };
        long Update()
        {
            var before = world.Looked;
            world.Form.GetVisibleYmaps(null!, world.Active);
            return world.Looked - before;
        }
        Assert.Equal(2000, Update());
        Assert.Equal(0, Update());
        world.Maps[3].AllEntities[5].SetPosition(new Vector3(1, 2, 3)); // is no matter of the project
        Assert.Equal(0, Update());
        world.Maps[3].AllEntities[5].SetArchetypeName(2);
        Assert.Equal(100, Update());
        Assert.Equal(2u, world.Maps[3].AllEntities[5].Archetype!.Hash.Hash);
        Assert.Equal(0, Update()); // it does not take its own changes for those of others
        world.Files.AddProjectArchetype(world.Create(2));
        Assert.Equal(2000, Update());
        Assert.Equal(0, Update());
        world.Active.Remove(7);
        Assert.Equal(0, Update());
        world.Active.Add(7, world.Maps[6]);
        Assert.Equal(100, Update());
        world.Maps[2].AddEntity(world.CreateEntity(world.Maps[2], 3));
        Assert.Equal(101, Update());
        world.Form.CurrentProjectFile = null;
        world.Form.GetVisibleYmaps(null!, world.Active);
        Assert.Null(typeof(ProjectForm).GetField("projectarchetypes", Hidden)!.GetValue(world.Form)); // keeps no map alive
    }

    /// <summary>Another thread changes names and archetypes while the frames are made. The last change must not get lost.</summary>
    [Fact]
    public void NoChangeOfAnotherThreadIsLost()
    {
        var world = new World();
        var map = new YmapFile { Loaded = true, _CMapData = new CMapData { name = 1 } };
        map.AllEntities = [.. Enumerable.Range(0, 200).Select(_ => world.CreateEntity(map, 1))];
        world.Maps.Add(map);
        world.Active.Add(1, map);
        world.Form.CurrentProjectFile = new ProjectFile { YtypFiles = [new YtypFile()] };
        uint[] names = [1, 2, 3, 5, 6, 7]; // no interiors
        for (var round = 0; round < 200; round++)
        {
            var editor = Task.Run(() =>
            {
                var random = new Random(round);
                for (var i = 0; i < 100; i++)
                {
                    map.AllEntities[random.Next(200)].SetArchetypeName(names[random.Next(names.Length)]);
                }
            });
            while (!editor.IsCompleted)
            {
                world.Form.GetVisibleYmaps(null!, world.Active);
            }
            editor.Wait();
            world.Form.GetVisibleYmaps(null!, world.Active);
            Assert.All(map.AllEntities, entity => Assert.Equal(entity._CEntityDef.archetypeName, entity.Archetype!.Hash));
        }
    }
}
