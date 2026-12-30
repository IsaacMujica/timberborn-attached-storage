using System;
using System.Collections.Generic;
using HarmonyLib;
using Timberborn.MechanicalSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Adds an emergency battery's power to its own building only. The grid has one efficiency for all its buildings, so a stock
    /// battery always feeds everyone; here the building's node answers for itself while its battery gives. Main thread only.
    /// </summary>
    internal static class BatteryPower
    {
        private static readonly Dictionary<MechanicalNode, AttachedBattery> ByHost = new Dictionary<MechanicalNode, AttachedBattery>();
        private static Action<MechanicalNodeActuals, int> _setPowerInput;
        private static AccessTools.FieldRef<MechanicalNode, float> _inputMultiplier;

        /// <summary>False when a game update moved something: then batteries do nothing.</summary>
        public static bool Ready { get; private set; }

        public static void Patch(Harmony harmony)
        {
            var node = typeof(MechanicalNode);
            var set = AccessTools.Method(typeof(MechanicalNodeActuals), "SetPowerInput", new[] { typeof(int) });
            var potential = AccessTools.Method(node, nameof(MechanicalNode.CanPotentiallyBePowered));
            var efficiency = AccessTools.PropertyGetter(node, nameof(MechanicalNode.PowerEfficiency));
            var powered = AccessTools.PropertyGetter(node, nameof(MechanicalNode.Powered));
            var consuming = AccessTools.PropertyGetter(node, nameof(MechanicalNode.IsConsuming));
            if (set == null || potential == null || efficiency == null || powered == null || consuming == null)
                throw new MissingMemberException("MechanicalNode");
            _setPowerInput = (Action<MechanicalNodeActuals, int>)Delegate.CreateDelegate(typeof(Action<MechanicalNodeActuals, int>), set);
            _inputMultiplier = AccessTools.FieldRefAccess<MechanicalNode, float>("_inputMultiplier");
            harmony.Patch(efficiency, postfix: new HarmonyMethod(typeof(BatteryPower), nameof(Efficiency)));
            harmony.Patch(powered, postfix: new HarmonyMethod(typeof(BatteryPower), nameof(Powered)));
            harmony.Patch(potential, postfix: new HarmonyMethod(typeof(BatteryPower), nameof(Powered)));
            harmony.Patch(consuming, postfix: new HarmonyMethod(typeof(BatteryPower), nameof(Consuming)));
            Ready = true;
        }

        public static AttachedBattery Of(MechanicalNode host) =>
            host != null && ByHost.TryGetValue(host, out var battery) ? battery : null;

        /// <summary>One battery per building: false when the building already has one.</summary>
        public static bool TryClaim(MechanicalNode host, AttachedBattery battery) => ByHost.TryAdd(host, battery);

        public static void Release(MechanicalNode host, AttachedBattery battery)
        {
            if (Of(host) == battery) ByHost.Remove(host);
        }

        public static void Clear() => ByHost.Clear();

        /// <summary>What the building itself asks for, without recharging: the game's own rule in MechanicalNode.</summary>
        public static int OwnDemand(MechanicalNode host, int nominal) =>
            host.Active ? UnityEngine.Mathf.CeilToInt(nominal * _inputMultiplier(host)) : 0;

        /// <summary>Sets the building's demand on the grid; the game sets it again itself whenever the building changes.</summary>
        public static void SetDemand(MechanicalNode host, int value) => _setPowerInput(host.Actuals, value);

        private static void Efficiency(MechanicalNode __instance, ref float __result)
        {
            if (ByHost.Count == 0 || !ByHost.TryGetValue(__instance, out var battery) || battery.Share <= 0f) return;
            __result = Math.Min(1f, __result + battery.Share);
        }

        private static void Powered(MechanicalNode __instance, ref bool __result)
        {
            if (__result || ByHost.Count == 0 || !ByHost.TryGetValue(__instance, out var battery)) return;
            __result = battery.Share > 0f;
        }

        // An idle building that only recharges its battery must not look or sound busy.
        private static void Consuming(MechanicalNode __instance, ref bool __result)
        {
            if (!__result || ByHost.Count == 0 || !ByHost.TryGetValue(__instance, out var battery)) return;
            __result = battery.OwnDemand > 0;
        }
    }
}
