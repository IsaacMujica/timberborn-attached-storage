using TimberbornAttachedStorage;

var fails = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; }

Check(AttachedRoomMath.WithRoom(20, 30, 50) == 50, "Grill: recipe 20 + one crate 30 = 50");
Check(AttachedRoomMath.WithRoom(20, 60, 80) == 80, "two crates: 80");
Check(AttachedRoomMath.WithRoom(0, 30, 30) == 0, "good not in the current recipe stays 0");
Check(AttachedRoomMath.WithRoom(20, 0, 20) == 20, "no attachment: recipe amount (stock)");
Check(AttachedRoomMath.WithRoom(50, 30, 50) == 50, "another mod already added the room: not counted twice");
Check(AttachedRoomMath.WithRoom(20, 30, 10) == 20, "storable below recipe never lowers the recipe amount");
// Shares: 60 own room, two crates of 270 and 30 (limit 360).
Check(AttachedRoomMath.Held(360, 360, 300, 0, 270) == 270 && AttachedRoomMath.Held(360, 360, 300, 270, 30) == 30, "full building: both crates full");
Check(AttachedRoomMath.Held(100, 360, 300, 0, 270) == 40 && AttachedRoomMath.Held(100, 360, 300, 270, 30) == 0, "building fills first, then the first crate");
Check(AttachedRoomMath.Held(50, 360, 300, 0, 270) == 0, "below the building's own room: crate 0, not negative");
Check(AttachedRoomMath.BaseLimit(0, 270) == 0 && AttachedRoomMath.Held(270, 0, 270, 0, 270) == 270, "recipe switched: own part 0, crate keeps its 270");
// Base game pile of 20 beside a Gear Workshop with 10 own room for planks.
Check(AttachedRoomMath.WithRoom(10, 20, 30) == 30 && AttachedRoomMath.BaseLimit(30, 20) == 10, "pile of 20: workshop total 30, own part 10");
Check(AttachedRoomMath.Held(6, 30, 20, 0, 20) == 0 && AttachedRoomMath.Held(16, 30, 20, 0, 20) == 6, "pile shows what goes over the workshop's own 10");
BatteryCheck.Run(Check);
// Game members the patch needs (pass the game's Managed folder).
if (args.Length > 0)
{
    var ctx = new System.Runtime.Loader.AssemblyLoadContext("game", true);
    ctx.Resolving += (c, n) => { var f = Path.Combine(args[0], n.Name + ".dll"); return File.Exists(f) ? c.LoadFromAssemblyPath(f) : null; };
    const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var ws = ctx.LoadFromAssemblyPath(Path.Combine(args[0], "Timberborn.Workshops.dll"));
    var inv = ctx.LoadFromAssemblyPath(Path.Combine(args[0], "Timberborn.InventorySystem.dll"));
    var m = ws.GetType("Timberborn.Workshops.RecipeGoodDisallower")?.GetMethod("AllowedAmount", F, new[] { typeof(string) });
    Check(m != null && m.ReturnType == typeof(int) && m.GetParameters()[0].Name == "goodId", "RecipeGoodDisallower.AllowedAmount(string goodId) : int");
    var ui = ctx.LoadFromAssemblyPath(Path.Combine(args[0], "Timberborn.StockpilesUI.dll")).GetType("Timberborn.StockpilesUI.StockpileInventoryFragment");
    Check(ui?.GetMethod("UpdateFragment", F) != null && ui.GetField("_inventory", F)?.FieldType.Name == "Inventory"
        && ui.GetField("_capacityAmount", F)?.FieldType.Name == "Label" && ui.GetField("_progressBar", F)?.FieldType.FullName == "Timberborn.CoreUI.ProgressBar",
        "StockpileInventoryFragment: UpdateFragment, _inventory, _capacityAmount, _progressBar");
    var fld = inv.GetType("Timberborn.InventorySystem.Inventory")?.GetField("_goodDisallower", F);
    Check(fld?.FieldType.Name == "IGoodDisallower", "Inventory._goodDisallower : IGoodDisallower");
    Check(inv.GetType("Timberborn.InventorySystem.Inventory")?.GetMethod("OnDisallowedGoodsChanged", F)?.GetParameters().Length == 2, "Inventory.OnDisallowedGoodsChanged(sender, e)");
    BatteryCheck.Members(ctx, args[0], Check);
    // Also pass the built TimberbornAttachedStorage.dll and 0Harmony.dll.
    // Drawn fill level of an attached storage (FillLook).
    var look = ctx.LoadFromAssemblyPath(Path.Combine(args[0], "Timberborn.StockpileVisualization.dll")).GetType("Timberborn.StockpileVisualization.StockpileVisualizers");
    Check(look?.GetField("_currentVisualizer", F)?.FieldType.GetMethod("UpdateAmount", new[] { typeof(int) }) != null
        && look.GetMethod("SetCurrentVisualizer", F) != null && look.GetMethod("OnInventoryChanged", F) != null, "StockpileVisualizers: _currentVisualizer.UpdateAmount(int), SetCurrentVisualizer, OnInventoryChanged");
    if (args.Length > 2)
    {
        EmptyingCheck.Run(ctx, args[0], args[1], args[2], Check);
        SharingCheck.Run(ctx, args[0], args[1], Check);
        BelowCheck.Run(ctx, args[0], args[1], Check);
    }
    else Console.WriteLine("not run: emptying and sharing (needs the mod DLL and 0Harmony.dll)");
}
Check(AttachedRoomMath.Shown(0, 60, 45) == 0 && AttachedRoomMath.Shown(1, 270, 45) == 1 && AttachedRoomMath.Shown(30, 60, 45) == 22
    && AttachedRoomMath.Shown(59, 60, 45) == 44 && AttachedRoomMath.Shown(70, 60, 45) == 45, "goods drawn: none when empty, some when not, all only when full");
Console.WriteLine(fails == 0 ? "all passed" : fails + " failed");
return fails == 0 ? 0 : 1;
