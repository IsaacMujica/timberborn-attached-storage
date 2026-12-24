// Runs the rewrite on real save data: SafeRemoval.Tests <Managed folder> <maps folder> <save.timber>...
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using SafeRemoval;
using Timberborn.Coordinates;
using Timberborn.SerializationSystem;
using Timberborn.WorldSerialization;
using UnityEngine;

internal static class Program
{
    private static int Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(args[0], name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        Run(args);
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string[] args)
    {
        TestTiles();
        TestChoice();
        TestCounter();
        var maps = Directory.GetFiles(args[1], "*.txt").Select(path => new WorldRewriter("Test." + Path.GetFileNameWithoutExtension(path), ReadMap(path), _ => default)).ToArray();
        var templates = Directory.GetFiles(args[1], "*.txt").SelectMany(path => ReadMap(path).Buildings.Keys).ToHashSet();
        foreach (var save in args.Skip(2))
        {
            TestSave(save, maps, templates);
        }
    }

    private static StandInMap ReadMap(string path)
    {
        using var reader = new StreamReader(path);
        return StandInMap.Parse(reader);
    }

    private static void TestTiles()
    {
        var rewriter = new WorldRewriter("Test", StandInMap.Parse(new StringReader("# comment\nA=P*2x3\nB=\n")), _ => default);
        var world = new SerializedWorld(Timberborn.Versioning.Version.Create("1.1.2.9"));
        AddBuilding(world, "A", new Vector3Int(10, 20, 3), Orientation.Cw90);
        AddBuilding(world, "B", new Vector3Int(1, 1, 1), Orientation.Cw0);
        var site = AddBuilding(world, "A", new Vector3Int(5, 5, 5), Orientation.Cw0);
        site.GetOrAddComponent("BlockObjectState").Value.Set("Finished", false);
        rewriter.Store(world, Entities(world));
        var cells = world.Entities().Select(e => e.GetComponent("BlockObject").Value.Get<Vector3Int>("Coordinates")).ToHashSet();
        var expected = new HashSet<Vector3Int>();
        for (var x = 10; x < 13; x++)
        {
            for (var y = 19; y < 21; y++)
            {
                expected.Add(new Vector3Int(x, y, 3));
            }
        }
        Check(cells.SetEquals(expected), "tiles cover the turned 2x3 building and nothing else");
        Check(rewriter.Restore(world, Entities(world)) == 3 && world.Entities().Count() == 3, "tiles go away on restore");
    }

    private static void TestChoice()
    {
        string Store(string rule, bool shares, bool carries)
        {
            var world = new SerializedWorld(Timberborn.Versioning.Version.Create("1.1.2.9"));
            AddBuilding(world, "A", new Vector3Int(1, 1, 1), Orientation.Cw0).GetOrAddComponent("SingleGoodAllower");
            new WorldRewriter("Test", StandInMap.Parse(new StringReader("A=" + rule)), _ => new Surroundings(shares, carries)).Store(world, Entities(world));
            Check(!world.Entities().Any(e => e.HasComponent("SingleGoodAllower")), "the selected good stays with the original");
            return string.Join(",", world.Entities().Select(e => e.TemplateName));
        }
        Check(Store("P", true, true) == "P", "a full fit is always used");
        Check(Store("P?", false, true) == "P", "free cells allow the stand-in");
        Check(Store("P?", true, false) == "", "shared cells leave the place empty");
        Check(Store("P?;Q*1x2", true, false) == "", "nothing on top, so the carrier is not used");
        Check(Store("P?;Q*1x2", false, true) == "Q,Q", "the carrier is used when something stands on it");
    }

    private static void TestCounter()
    {
        var rewriter = new WorldRewriter("Test", StandInMap.Parse(new StringReader("good:ModGood\n")), _ => default);
        var world = new SerializedWorld(Timberborn.Versioning.Version.Create("1.1.2.9"));
        foreach (var good in new[] { "ModGood", "Plank" })
        {
            var counter = AddBuilding(world, "ResourceCounter.IronTeeth", new Vector3Int(1, 1, 1), Orientation.Cw0);
            counter.GetOrAddComponent("ResourceCounter").Value.Set("GoodId", good);
            counter.GetOrAddComponent("ResourceCounter").Value.Set("Threshold", 7);
        }
        AddBuilding(world, "Other", new Vector3Int(2, 1, 1), Orientation.Cw0);
        var before = world.Entities().ToDictionary(e => e.Id, Text);
        string Goods() => string.Join(",", world.Entities().Where(e => e.HasComponent("ResourceCounter"))
            .Select(e => e.GetComponent("ResourceCounter").Value).Select(c => c.Get<string>("GoodId") + c.Get<int>("Threshold")).OrderBy(text => text));

        rewriter.Store(world, Entities(world));
        world = RoundTrip(world);
        Check(Goods() == "Log7,Plank7", "only the counter of the mod good counts logs, with its other settings kept");
        Check(world.Entities().Select(e => e.Id).ToHashSet().SetEquals(before.Keys), "counters keep their ids");
        Check(rewriter.Restore(world, Entities(world)) == 1, "one counter is restored");
        var after = world.Entities().ToDictionary(e => e.Id, Text);
        Check(after.Count == before.Count && before.All(e => after[e.Key] == e.Value), "restoring gives back the mod good");
    }

    private static SerializedEntity AddBuilding(SerializedWorld world, string template, Vector3Int coordinates, Orientation orientation)
    {
        var entity = new SerializedEntity(Guid.NewGuid(), template);
        entity.GetOrAddComponent("BlockObject").Value.Set("Coordinates", coordinates);
        entity.GetOrAddComponent("BlockObject").Value.Set("Orientation", orientation);
        world.AddEntity(entity);
        return entity;
    }

    private static void TestSave(string save, WorldRewriter[] rewriters, HashSet<string> templates)
    {
        var before = Read(save);
        var world = Read(save);
        foreach (var rewriter in rewriters)
        {
            rewriter.Store(world, Entities(world));
        }
        var written = RoundTrip(world);
        var modBuildings = before.Entities().Count(e => templates.Contains(e.TemplateName));
        Check(modBuildings > 0, "the save has mod buildings");
        Check(!written.Entities().Any(e => templates.Contains(e.TemplateName)), "no mod building is left in the entity list");
        var standIns = written.Entities().Count() - (before.Entities().Count() - modBuildings);
        foreach (var rewriter in rewriters.Where(r => r.HasStoredBuildings(written)))
        {
            rewriter.Restore(written, Entities(written));
        }
        var original = before.Entities().ToDictionary(e => e.Id, Text);
        var restored = written.Entities().ToDictionary(e => e.Id, Text);
        Check(original.Count == restored.Count && original.All(e => restored[e.Key] == e.Value), "restoring gives back every entity unchanged");
        Console.WriteLine($"{Path.GetFileName(save)}: {modBuildings} mod buildings, {standIns} stand-ins, round trip identical");
    }

    private static string Text(SerializedEntity entity)
    {
        var components = new SerializedObject();
        foreach (var name in entity.Components().OrderBy(name => name, StringComparer.Ordinal))
        {
            components.Set(name, entity.GetComponent(name).Value);
        }
        return entity.TemplateName + new SerializedObjectReaderWriter(null).WriteJson(components);
    }

    private static SerializedWorld Read(string save)
    {
        using var zip = ZipFile.OpenRead(save);
        using var stream = zip.GetEntry("world.json").Open();
        return Serializer.ReadFromSaveEntryStream(stream);
    }

    private static SerializedWorld RoundTrip(SerializedWorld world)
    {
        var stream = new MemoryStream();
        Serializer.WriteToSaveEntryStream(stream, world);
        return Serializer.ReadFromSaveEntryStream(new MemoryStream(stream.ToArray()));
    }

    private static WorldSerializer Serializer => new WorldSerializer(new SerializedObjectReaderWriter(null));

    private static List<SerializedEntity> Entities(SerializedWorld world)
    {
        return (List<SerializedEntity>)typeof(SerializedWorld).GetField("_entities", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception("FAILED: " + what);
        }
    }
}
