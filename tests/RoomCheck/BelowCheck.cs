using System.Reflection;
using System.Runtime.Loader;

/// <summary>New underground storage is refused under a building with a part below ground (a pump), with the game's own block types.</summary>
internal static class BelowCheck
{
    public static void Run(AssemblyLoadContext game, string managed, string modDll, Action<bool, string> check)
    {
        var blocks = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.BlockSystem.dll"));
        var vector = game.LoadFromAssemblyPath(Path.Combine(managed, "UnityEngine.CoreModule.dll")).GetType("UnityEngine.Vector3Int")!;
        Type T(string name) => blocks.GetType("Timberborn.BlockSystem." + name)!;
        var from = T("Blocks").GetMethod("From", new[] { T("BlockObjectSpec") })!;
        var position = T("PositionedBlocks").GetMethod("From")!;
        var below = game.LoadFromAssemblyPath(Path.GetFullPath(modDll)).GetType("TimberbornAttachedStorage.AttachedStorageRules")!.GetMethod("ReachesBelow")!;
        var full = Enum.Parse(T("BlockOccupations"), "All");

        // One tile, two high, base level 1, placed at height 4: ground level is 5.
        bool Reaches(bool occupied, bool underground)
        {
            var list = Array.CreateInstance(T("BlockSpec"), 2);
            for (var i = 0; i < 2; i++)
            {
                var block = Activator.CreateInstance(T("BlockSpec"))!;
                if (i == 1 || occupied) T("BlockSpec").GetProperty("Occupations")!.SetValue(block, full);
                if (i == 0) T("BlockSpec").GetProperty("Underground")!.SetValue(block, underground);
                list.SetValue(block, i);
            }
            var spec = Activator.CreateInstance(T("BlockObjectSpec"))!;
            T("BlockObjectSpec").GetProperty("Size")!.SetValue(spec, Activator.CreateInstance(vector, 1, 1, 2));
            var property = T("BlockObjectSpec").GetProperty("Blocks")!;
            var immutable = property.PropertyType.Assembly.GetType("System.Collections.Immutable.ImmutableArray")!;
            var create = immutable.GetMethods().First(m => m.Name == "Create" && m.GetParameters() is [{ ParameterType.IsArray: true }]);
            property.SetValue(spec, create.MakeGenericMethod(T("BlockSpec")).Invoke(null, new object[] { list }));
            var placement = Activator.CreateInstance(position.GetParameters()[1].ParameterType, Activator.CreateInstance(vector, 0, 0, 4))!;
            return (bool)below.Invoke(null, new[] { position.Invoke(null, new[] { from.Invoke(null, new[] { spec }), placement }), 5 })!;
        }
        check(Reaches(true, false), "a pump's pipe is below ground");
        check(Reaches(false, true), "an underground block is below ground");
        check(!Reaches(false, false), "an empty layer below ground doesn't count (Dance Pit)");
    }
}
