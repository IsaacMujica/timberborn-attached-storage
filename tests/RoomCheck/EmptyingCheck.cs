using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// "Empty goods to other warehouses" on the game's own Inventory, with the built mod DLL. A Lumber Mill with 13 logs and
/// 13 planks of its own room and racks of 100 logs. Haulers are played by taking what the game calls unwanted, in loads of
/// 20, as its EmptyingStarter does. Not covered: the button itself, ticks and real haulers.
/// </summary>
internal static class EmptyingCheck
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(AssemblyLoadContext game, string managed, string modDll, string harmonyDll, Action<bool, string> check)
    {
        game.LoadFromAssemblyPath(Path.GetFullPath(harmonyDll));
        var mod = game.LoadFromAssemblyPath(Path.GetFullPath(modDll));
        var inventories = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.InventorySystem.dll"));
        var goods = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.Goods.dll"));
        var inventoryType = inventories.GetType("Timberborn.InventorySystem.Inventory")!;
        var amountType = goods.GetType("Timberborn.Goods.GoodAmount")!;
        var storableType = goods.GetType("Timberborn.Goods.StorableGood")!;
        var storableAmountType = goods.GetType("Timberborn.Goods.StorableGoodAmount")!;
        // The recipe limit patch needs the running game. Without a recipe only the storable amounts limit the stock.
        mod.GetType("TimberbornAttachedStorage.AttachedRoom")!.GetField("_patched", F)!.SetValue(null, true);

        dynamic Amount(string good, int n) => Activator.CreateInstance(amountType, good, n)!;
        dynamic Mill(int logs)
        {
            var mill = Activator.CreateInstance(inventoryType, F, null, new object[1], null)!;
            inventoryType.GetField("_goodDisallower", F)!.SetValue(mill,
                Activator.CreateInstance(inventories.GetType("Timberborn.InventorySystem.NullGoodDisallower")!));
            var allowed = inventoryType.GetField("_allowedGoods", F)!.GetValue(mill)!;
            var add = allowed.GetType().GetMethod("Add", F, new[] { storableAmountType })!;
            foreach (var (how, good) in new[] { ("CreateAsGivable", "Log"), ("CreateAsTakeable", "Plank") })
            {
                var storable = storableType.GetMethod(how)!.Invoke(null, new object[] { good });
                add.Invoke(allowed, new[] { Activator.CreateInstance(storableAmountType, storable, 13) });
            }
            inventoryType.GetProperty("Capacity")!.SetValue(mill, 26);
            if (logs == 0) return mill;
            // As in a loaded game: the stock is there before any storage gives its room, and Inventory.Enable has looked at it.
            dynamic stock = inventoryType.GetField("_storage", F)!.GetValue(mill)!;
            stock.Add(Amount("Log", logs));
            inventoryType.GetMethod("CheckIfUnwantedStockAppeared", F)!.Invoke(mill, null);
            return mill;
        }
        int Haul(dynamic mill, int loads)
        {
            var taken = 0;
            while (loads-- > 0 && mill.HasUnwantedStock)
            {
                var load = 0;
                foreach (var good in mill.UnreservedUnwantedStock())
                {
                    load = Math.Min(20, (int)good.Amount);
                    break;
                }
                if (load == 0) break;
                mill.TakeExisting(Amount("Log", load));
                taken += load;
            }
            return taken;
        }

        foreach (var kind in new[] { "AttachedStorage", "AttachedSupply" })
        {
            var change = mod.GetType("TimberbornAttachedStorage." + kind)!.GetMethod("Change", F)!;
            void Change(object mill, int sign, bool closed)
            {
                var room = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(amountType))!;
                room.Add((object)Amount("Log", 100));
                change.Invoke(null, new object[] { mill, room, sign, closed });
            }
            int Shown(object mill) => (int)mod.GetType("TimberbornAttachedStorage.AttachedStorageRegistry")!.GetMethod("HeldEmptied", F)!
                .Invoke(null, new object[] { mill, (object)Amount("Log", 100) })!;
            void Attach(object mill, bool closed) => Change(mill, 1, closed);
            void Detach(object mill, bool closed) => Change(mill, -1, closed);
            void Switch(object mill, bool toEmpty) // as UpdateExtensions does
            {
                Detach(mill, !toEmpty);
                Attach(mill, toEmpty);
            }

            // The Dye House takes and makes Rust Red in different recipes, so the game lists it twice; the first entry counts.
            var twice = Mill(0);
            var entries = inventoryType.GetField("_allowedGoods", F)!.GetValue(twice)!;
            entries.GetType().GetMethod("Add", F, new[] { storableAmountType })!.Invoke(entries, new[] { Activator.CreateInstance(storableAmountType,
                storableType.GetMethod("CreateAsTakeable")!.Invoke(null, new object[] { "Log" }), 13) });
            Attach(twice, false);
            check(twice.LimitedAmount("Log") == 113 && twice.Capacity == 126, kind + ": a good listed twice gets the room once");
            Detach(twice, false);
            check(twice.LimitedAmount("Log") == 13 && twice.Capacity == 26, kind + ": and gives it back once");

            var one = Mill(0);
            Attach(one, false);
            one.GiveExisting(Amount("Log", 113));
            check(Haul(one, 9) == 0, kind + ": full and not emptied, nothing is taken");
            Switch(one, true);
            check(one.AmountInStock("Log") == 113 && one.UnwantedStockAmount() == 100 && one.HasUnwantedStock,
                kind + ": emptying moves nothing itself; 100 of the 113 become unwanted");
            check(one.UnreservedCapacity("Log") == 0 && one.UnreservedCapacity("Plank") == 13, kind + ": no more logs come in, planks still fit");
            var away = Haul(one, 2);
            check(away == 40 && one.AmountInStock("Log") == 73, kind + ": two loads gone");
            check(Shown(one) == 60, kind + ": and the storage shows the 60 it still holds, not 0");
            Switch(one, false);
            check(!one.HasUnwantedStock && Haul(one, 9) == 0 && one.AmountInStock("Log") + away == 113
                && one.UnreservedCapacity("Log") == 40 && one.Capacity == 126, kind + ": switched off half way, the other 73 stay and the room is back once");
            Switch(one, true);
            away += Haul(one, 99);
            check(one.AmountInStock("Log") == 13 && away == 100 && !one.HasUnwantedStock, kind + ": emptied to the building's own 13, 100 carried away");
            check(Shown(one) == 0, kind + ": and the storage shows 0");
            Detach(one, true);
            check(one.Capacity == 26 && one.LimitedAmount("Log") == 13, kind + ": removed while emptying, the building is as built");

            var two = Mill(0);
            Attach(two, false);
            Attach(two, false);
            two.GiveExisting(Amount("Log", 213));
            Switch(two, true);
            check(Shown(two) == 100, kind + ": two racks, one emptied: it shows its own 100");
            check(Haul(two, 99) == 100 && two.AmountInStock("Log") == 113 && two.LimitedAmount("Log") == 113 && two.Capacity == 226,
                kind + ": two racks, one emptied: the other keeps its 100");
            Switch(two, false);
            check(two.LimitedAmount("Log") == 213 && two.Capacity == 226, kind + ": switched off, both have room again");

            var halfway = Mill(73);
            Attach(halfway, true);
            check(halfway.UnreservedCapacity("Plank") == 13 && Haul(halfway, 99) == 60 && halfway.AmountInStock("Log") == 13,
                kind + ": reload while emptying: it goes on, nothing lost or doubled");
            var full = Mill(113);
            Attach(full, false);
            check(!full.HasUnwantedStock && full.AmountInStock("Log") == 113 && full.UnreservedCapacity("Log") == 0,
                kind + ": reload of a full rack that isn't emptied: nothing is unwanted");
        }
    }
}
