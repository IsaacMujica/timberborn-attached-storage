using System.Runtime.Loader;
using TimberbornAttachedStorage;

/// <summary>The emergency battery against a stand-in grid: shortages, pauses, the emergency switch and recharging.</summary>
internal static class BatteryCheck
{
    private const float Tick = 24f / 1000f; // any small step gives the same result

    // The battery's own tick, with a grid that has other buildings and only knows supply and demand.
    private sealed class Sim
    {
        public float Charge = 600, Share, Delivered;
        public bool Emergency, Working = true;
        public int Supply, Others, Power = 50, Rate = 25, Recharging, Worst = int.MaxValue;

        public void Run(float hours)
        {
            for (var t = 0f; t < hours - Tick / 2; t += Tick)
            {
                var own = Working ? Power : 0;
                var surplus = Supply - Others - own - Recharging;
                Recharging = BatteryMath.Recharge(Rate, surplus + Recharging, 600 - Charge, Tick);
                var demand = Others + own + Recharging;
                if (Recharging > 0) Worst = Math.Min(Worst, Supply - demand);
                var grid = demand <= 0 ? (Supply > 0 ? 1f : 0f) : Math.Min(1f, (float)Supply / demand);
                Share = BatteryMath.Share(grid, Emergency, Charge, own, Tick);
                var used = BatteryMath.Used(Share, own, Tick);
                Delivered += used;
                Charge = Math.Clamp(Charge + Recharging * Tick - used, 0, 600);
            }
        }
    }

    public static void Run(Action<bool, string> check)
    {
        bool Near(float a, float b, float by = 1.5f) => Math.Abs(a - b) <= by;

        var s = new Sim();
        s.Run(11.5f);
        check(s.Share == 1f && s.Charge > 0, "no power, 50 hp building: still full speed after 11.5 h");
        s.Run(1f);
        check(s.Share == 0f && s.Charge == 0f && Near(s.Delivered, 600), "empty after 12 h, and it gave exactly its 600 hph");

        s = new Sim { Supply = 60, Others = 50 }; // 60 of 100 hp
        s.Run(5);
        check(Near(s.Share * 100, 40, 0.01f) && Near(s.Charge, 500), "grid at 60%: gives the missing 40% of its own building only");

        s = new Sim { Supply = 60, Others = 50, Emergency = true };
        s.Run(5);
        check(s.Share == 0f && s.Charge == 600f, "Keep for emergencies: not used at 60%");
        s.Supply = 49;
        s.Run(5);
        check(Near(s.Share * 100, 51, 0.01f), "Keep for emergencies: used below 50%");

        s = new Sim { Working = false };
        s.Run(24);
        check(s.Share == 1f && s.Charge == 600f, "idle building: ready to start, nothing used, nothing lost in a day");

        s = new Sim { Charge = 0, Supply = 200, Others = 50 };
        s.Run(23.5f);
        var almost = s.Charge;
        s.Run(1);
        check(almost < 600 && s.Charge == 600f && s.Recharging == 0 && s.Worst >= 0, "recharges at 25 hp in a day, then stops");
        s = new Sim { Charge = 0, Supply = 110, Others = 50 };
        s.Run(10);
        check(s.Recharging == 10 && Near(s.Charge, 100) && s.Worst == 0, "only 10 hp spare: takes 10, never causes a shortage");
        s.Others = 70;
        s.Run(Tick);
        check(s.Recharging == 0, "stops recharging as soon as others need the power");
        s = new Sim { Charge = 300, Supply = 0, Working = false };
        s.Run(10);
        check(s.Recharging == 0 && s.Charge == 300f, "no supply: no recharge");
        check(BatteryMath.Share(0f, false, 1f, 500, 1f) == 1f / 500f, "last bit of charge: only what is left");
        check(BatteryMath.Share(1f, false, 600, 50, Tick) == 0f && BatteryMath.Recharge(25, -40, 100, Tick) == 0, "enough power: nothing given; shortage: nothing taken");
    }

    /// <summary>The members of the game that BatteryPower patches or calls.</summary>
    public static void Members(AssemblyLoadContext game, string managed, Action<bool, string> check)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var dll = game.LoadFromAssemblyPath(Path.Combine(managed, "Timberborn.MechanicalSystem.dll"));
        var node = dll.GetType("Timberborn.MechanicalSystem.MechanicalNode");
        check(node?.GetField("_inputMultiplier", F)?.FieldType == typeof(float)
            && node.GetProperty("PowerEfficiency", F)?.PropertyType == typeof(float) && node.GetProperty("Powered", F)?.PropertyType == typeof(bool)
            && node.GetProperty("IsConsuming", F)?.PropertyType == typeof(bool) && node.GetMethod("CanPotentiallyBePowered", F)?.ReturnType == typeof(bool)
            && dll.GetType("Timberborn.MechanicalSystem.MechanicalNodeActuals")?.GetMethod("SetPowerInput", F, new[] { typeof(int) }) != null,
            "MechanicalNode: _inputMultiplier, PowerEfficiency, Powered, IsConsuming, CanPotentiallyBePowered; Actuals.SetPowerInput(int)");
    }
}
