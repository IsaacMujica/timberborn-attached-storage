using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// One storage that touches several buildings, on the game's own Inventory with the built mod DLL. Each building has 13 logs
/// of its own room; each storage has 100. Attaching and removing follow Extend and Shrink of the two classes, which need the
/// running game themselves. Not covered: finding the buildings, ticks, real haulers, the windows.
/// </summary>
internal static class SharingCheck
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Own = 13, Room = 100;

    public static void Run(AssemblyLoadContext game, string managed, string modDll, Action<bool, string> check)
    {
        var mod = game.LoadFromAssemblyPath(Path.GetFullPath(modDll));
        var inventories = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.InventorySystem.dll"));
        var goods = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.Goods.dll"));
        var t = new Types(mod, inventories, goods);
        mod.GetType("TimberbornAttachedStorage.AttachedRoom")!.GetField("_patched", F)!.SetValue(null, true);

        foreach (var kind in new[] { "AttachedStorage", "AttachedSupply" })
        {
            var w = new World(t, kind);
            var s = w.Storage();
            var a = w.Building(0);
            var b = w.Building(0);
            s.Attach(a);
            check(a.Limit == 113 && !s.Shared, kind + ": one building gets all the room");
            s.Attach(b);
            check(a.Limit == 113 && b.Limit == 113 && s.Shared, kind + ": two empty buildings: each may use all of it");
            a.Give(63);
            check(a.Limit == 113 && b.Limit == 63 && b.Free == 63, kind + ": one uses 50, the other can use the other 50");
            b.Give(63);
            check(a.Free == 0 && b.Free == 0 && a.Stock + b.Stock == Own * 2 + Room, kind + ": full: 100 stored once, not twice");
            a.Take(20);
            check(b.Free == 0, kind + ": room set free is given on at the next tick, not in the middle of a delivery");
            s.Tick();
            check(a.Free == 20 && b.Free == 20, kind + ": then both may fill it");
            a.Book(20);
            check(b.Free == 0, kind + ": a hauler on its way to one building books the room for both");
            a.Unbook(20);
            a.Give(20);
            check(a.Stock == 63 && b.Limit == 63 && b.Free == 0, kind + ": and delivers");
            s.Detach(a);
            check(a.Limit == Own && a.Unwanted == 50 && b.Limit == 113 && !s.Shared, kind + ": one building gone: the other gets all the room");
            s.Detach(b);
            check(b.Limit == Own && b.Capacity == Own * 2, kind + ": removed, the building is as built");

            w = new World(t, kind);
            s = w.Storage();
            a = w.Building(113);
            b = w.Building(113);
            s.Attach(a);
            s.Attach(b);
            check(a.Unwanted == 0 && b.Unwanted == 0 && a.Free == 0 && b.Free == 0, kind + ": older save filled twice: nothing is lost or unwanted");
            a.Take(60);
            s.Tick();
            check(a.Free == 0 && b.Free == 0, kind + ": its extra goods are used up before more come in");
            a.Take(50);
            s.Tick();
            check(a.Stock == 3 && a.Free == 10 && b.Free == 0, kind + ": then only the building's own room is free");
            s.PassOn();
            check(a.Stock == 13 && b.Stock == 103, kind + ": a building that lacks goods gets them from the shared storage");
            s.PassOn();
            check(a.Stock == 13 && b.Stock == 103, kind + ": once, only for its own room");

            w = new World(t, kind);
            s = w.Storage();
            var alone = w.Storage();
            a = w.Building(0);
            b = w.Building(0);
            s.Attach(a);
            alone.Attach(a);
            s.Attach(b);
            a.Give(113);
            check(b.Free == 113, kind + ": a building fills its own storage before the shared one");

            string? bad = null;
            for (var seed = 0; seed < 1500 && bad == null; seed++) bad = Play(t, kind, seed);
            check(bad == null, kind + ": 1500 random games with 1 to 3 storages and 2 to 4 buildings" + (bad == null ? "" : ": " + bad));
        }
    }

    // Goods come, go and are booked at random; storages attach and detach. What must always hold is checked after each step.
    private static string? Play(Types t, string kind, int seed)
    {
        var random = new Random(seed);
        var w = new World(t, kind);
        var storages = Enumerable.Range(0, random.Next(1, 4)).Select(_ => w.Storage()).ToList();
        var buildings = Enumerable.Range(0, random.Next(2, 5)).Select(_ => w.Building(0)).ToList();
        var filledTwice = seed % 3 == 0; // a save from before 0.4.8
        foreach (var s in storages)
            foreach (var b in buildings)
                if (random.Next(4) > 0) s.Attach(b);
        if (filledTwice)
        {
            buildings = buildings.Select(_ => w.Building(Own + Room * storages.Count)).ToList();
            foreach (var s in storages) foreach (var b in buildings) s.Attach(b);
        }
        var most = storages.Select(s => Math.Max(Room, s.Used)).ToList();
        for (var step = 0; step < 120; step++)
        {
            var b = buildings[random.Next(buildings.Count)];
            var what = random.Next(6);
            var n = random.Next(1, 40);
            if (what == 0 && b.Free > 0) b.Give(Math.Min(n, b.Free));
            else if (what == 1 && b.Free > 0) b.Book(Math.Min(n, b.Free));
            else if (what == 2 && b.Booked > 0)
            {
                n = Math.Min(n, b.Booked);
                b.Unbook(n);
                if (b.Free < n) return $"seed {seed} step {step}: a booked delivery no longer fits";
                b.Give(n);
            }
            else if (what == 3 && b.Stock > 0) b.Take(Math.Min(n, b.Stock));
            else if (what == 4) foreach (var s in storages) s.Tick();
            else if (what == 5) storages[random.Next(storages.Count)].PassOn();

            foreach (var x in buildings)
            {
                if (x.Stock + x.Booked > x.Limit || x.Unwanted > 0) return $"seed {seed} step {step}: {x.Stock}+{x.Booked} over the limit {x.Limit}";
                if (x.Listed != x.Free > 0) return $"seed {seed} step {step}: the district lists free room {x.Listed}, but it is {x.Free}";
            }
            for (var i = 0; i < storages.Count; i++)
            {
                if (storages[i].Used > most[i]) return $"seed {seed} step {step}: {storages[i].Used} in a storage of {Room}, {most[i]} at the start";
            }
        }
        foreach (var b in buildings) if (b.Booked > 0) b.Unbook(b.Booked);
        foreach (var b in buildings) if (b.Stock > 0) b.Take(b.Stock);
        for (var i = 0; i < 3; i++) foreach (var s in storages) s.Tick();
        foreach (var b in buildings)
        {
            var all = Own + Room * storages.Count(s => s.Has(b));
            if (b.Limit != all) return $"seed {seed}: empty again, but the limit is {b.Limit}, not {all}";
        }
        foreach (var s in storages) foreach (var b in buildings) if (s.Has(b)) s.Detach(b);
        return buildings.All(b => b.Limit == Own && b.Capacity == Own * 2) ? null : $"seed {seed}: not as built after removal";
    }

    private sealed class Types
    {
        public readonly Assembly Mod, Inventories;
        public readonly Type Inventory, Amount, Storable, StorableAmount;

        public Types(Assembly mod, Assembly inventories, Assembly goods)
        {
            Mod = mod;
            Inventories = inventories;
            Inventory = inventories.GetType("Timberborn.InventorySystem.Inventory")!;
            Amount = goods.GetType("Timberborn.Goods.GoodAmount")!;
            Storable = goods.GetType("Timberborn.Goods.StorableGood")!;
            StorableAmount = goods.GetType("Timberborn.Goods.StorableGoodAmount")!;
        }

        public dynamic Logs(int n) => Activator.CreateInstance(Amount, "Log", n)!;
        public Type OfMod(string name) => Mod.GetType("TimberbornAttachedStorage." + name)!;
    }

    private sealed class World
    {
        public readonly Types T;
        public readonly string Kind;
        public readonly object Registry;

        public World(Types t, string kind)
        {
            T = t;
            Kind = kind;
            Registry = Activator.CreateInstance(t.OfMod("AttachedStorageRegistry"))!;
        }

        public Building Building(int logs) => new Building(this, logs);
        public Storage Storage() => new Storage(this);
    }

    private sealed class Building
    {
        public readonly dynamic Inventory;
        private readonly Types _t;
        public readonly List<Storage> Storages = new List<Storage>();
        public bool Listed = true; // as the district's list of buildings with free room, which looks only at events

        public Building(World w, int logs)
        {
            _t = w.T;
            var type = _t.Inventory;
            object made = Activator.CreateInstance(type, F, null, new object[1], null)!;
            type.GetField("_goodDisallower", F)!.SetValue(made,
                Activator.CreateInstance(_t.Inventories.GetType("Timberborn.InventorySystem.NullGoodDisallower")!));
            var allowed = type.GetField("_allowedGoods", F)!.GetValue(made)!;
            var storable = _t.Storable.GetMethod("CreateAsGivable")!.Invoke(null, new object[] { "Log" });
            allowed.GetType().GetMethod("Add", F, new[] { _t.StorableAmount })!.Invoke(allowed, new[] { Activator.CreateInstance(_t.StorableAmount, storable, Own) });
            type.GetProperty("Capacity")!.SetValue(made, Own * 2);
            Inventory = made;
            if (logs > 0)
            {
                dynamic stock = type.GetField("_storage", F)!.GetValue(made)!;
                stock.Add(_t.Logs(logs));
                type.GetMethod("CheckIfUnwantedStockAppeared", F)!.Invoke(made, null);
            }
            var changed = type.GetEvent("InventoryChanged")!;
            changed.AddEventHandler(made, Delegate.CreateDelegate(changed.EventHandlerType!, this,
                typeof(Building).GetMethod(nameof(OnChanged), F)!.MakeGenericMethod(changed.EventHandlerType!.GetGenericArguments()[0])));
        }

        private void OnChanged<TArgs>(object sender, TArgs e)
        {
            Listed = Free > 0;
            foreach (var storage in Storages.ToArray()) storage.Changed(this);
        }

        public int Stock => Inventory.AmountInStock("Log");
        public int Booked => Inventory.ReservedCapacity("Log");
        public int Limit => Inventory.LimitedAmount("Log");
        public int Free => Inventory.UnreservedCapacity("Log");
        public int Capacity => Inventory.Capacity;
        public int Unwanted => Inventory.UnwantedStockAmount();
        public void Give(int n) => Inventory.GiveExisting(_t.Logs(n));
        public void Take(int n) => Inventory.TakeExisting(_t.Logs(n));
        public void Book(int n) => Inventory.ReserveCapacity(_t.Logs(n));
        public void Unbook(int n) => Inventory.UnreserveCapacity(_t.Logs(n));
    }

    private sealed class Storage
    {
        private readonly World _w;
        private readonly object _part, _room;
        private readonly IDictionary _extended;
        private readonly Type _list;
        private readonly MethodInfo _change;

        public Storage(World w)
        {
            _w = w;
            var type = w.T.OfMod(w.Kind);
            _part = Activator.CreateInstance(type)!;
            _room = type.GetField("_room", F)!.GetValue(_part)!;
            _extended = (IDictionary)type.GetField("_extended", F)!.GetValue(_part)!;
            _list = typeof(List<>).MakeGenericType(w.T.Amount);
            _change = type.GetMethod("Change", F)!;
        }

        private object Call(object on, string name, params object?[] args) => on.GetType().GetMethod(name, F)!.Invoke(on, args)!;

        public bool Shared => (bool)_room.GetType().GetProperty("Active")!.GetValue(_room)!;
        public bool Has(Building b) => _extended.Contains((object)b.Inventory);
        public int Used => _extended.Keys.Cast<object>().Sum(host => (int)Call(_w.Registry, "Used", host, _part, "Log"));
        public void Tick() => Call(_room, "Tick", _w.Registry, Room);
        public void PassOn() => Call(_room, "PassOn", _w.Registry);
        public void Changed(Building b) => Call(_room, "BuildingChanged", _w.Registry, Room, (object)b.Inventory);

        public void Attach(Building b)
        {
            object host = b.Inventory;
            var added = (IList)Activator.CreateInstance(_list)!;
            added.Add((object)_w.T.Logs(Room));
            _extended[host] = added;
            var switched = Call(_room, "CountBuildings");
            Call(_w.Registry, "Add", host, _part);
            b.Storages.Add(this);
            _change.Invoke(null, new object[] { host, added, 1, false });
            Call(_room, "Settle", _w.Registry, Room, switched);
        }

        public void Detach(Building b)
        {
            object host = b.Inventory;
            var added = _extended[host];
            _extended.Remove(host);
            Call(_w.Registry, "Remove", host, _part);
            var switched = Call(_room, "CountBuildings");
            b.Storages.Remove(this);
            _change.Invoke(null, new object[] { host, added!, -1, false });
            Call(_room, "Settle", _w.Registry, Room, switched);
        }
    }
}
