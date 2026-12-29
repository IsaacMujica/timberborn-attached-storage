using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.Goods;
using Timberborn.InventorySystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// The game caps a building's stock of a good at Min(disallower.AllowedAmount, storable amount)
    /// (Inventory.LimitedAmount). Workshops use RecipeGoodDisallower, whose allowed amount is the recipe's own
    /// capacity, so raising only the storable amount never gave room above the recipe amount, in Input or Output mode.
    /// This keeps, per building and good, the room attached storages added, and adds it to the recipe amount.
    /// </summary>
    internal static class AttachedRoom
    {
        private static readonly FieldInfo DisallowerField =
            typeof(Inventory).GetField("_goodDisallower", BindingFlags.Instance | BindingFlags.NonPublic);
        // What the game itself runs when a building's recipe changes its limits.
        private static readonly MethodInfo OnLimitChanged =
            typeof(Inventory).GetMethod("OnDisallowedGoodsChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Dictionary<object, Entry> ByDisallower = new Dictionary<object, Entry>();

        private static bool _patched;

        private sealed class Entry
        {
            public Inventory Inventory;
            public readonly Dictionary<string, int> Extra = new Dictionary<string, int>();
        }

        /// The list is static for the game patch: without this the closed town would stay in memory.
        public static void Clear() => ByDisallower.Clear();

        /// Adds (or with a negative amount removes) attached room for one good of a building.
        public static void Change(Inventory target, string goodId, int amount)
        {
            var disallower = DisallowerField?.GetValue(target);
            if (disallower == null) return;
            if (!ByDisallower.TryGetValue(disallower, out var entry))
            {
                if (amount <= 0) return;
                EnsurePatched();
                ByDisallower[disallower] = entry = new Entry { Inventory = target };
            }
            entry.Extra.TryGetValue(goodId, out var now);
            now = Math.Max(0, now + amount);
            if (now > 0) entry.Extra[goodId] = now;
            else entry.Extra.Remove(goodId);
            if (entry.Extra.Count == 0) ByDisallower.Remove(disallower);
        }

        /// <summary>
        /// Tells the building that its limits changed. The game looks for stock above a limit only when a recipe changes, so
        /// without this its haulers would leave the goods of a removed or emptied storage where they are. The district also
        /// lists a building as having free room only when it hears of a change.
        /// </summary>
        public static void LimitChanged(Inventory target, List<GoodAmount> goods)
        {
            if (OnLimitChanged == null || !target.Enabled) return;
            foreach (var good in goods) OnLimitChanged.Invoke(target, new object[] { target, new DisallowedGoodsChangedEventArgs(good.GoodId) });
        }

        /// <summary>
        /// Patches the game's limit check once, when the first storage adds room: towns without attached storage keep the
        /// game's own method.
        /// </summary>
        public static void EnsurePatched()
        {
            if (_patched) return;
            _patched = true;
            try
            {
                Patch(new Harmony(AttachedStorageModStarter.HarmonyId));
            }
            catch (Exception e)
            {
                // Without it a workshop keeps the recipe's own stock limit; the attached room stays unused.
                UnityEngine.Debug.LogError("[AttachedStorage] Recipe limit patch failed; workshops keep the recipe's stock limit. " + e);
            }
        }

        private static void Patch(Harmony harmony)
        {
            var type = AccessTools.TypeByName("Timberborn.Workshops.RecipeGoodDisallower");
            var method = type == null ? null : AccessTools.Method(type, "AllowedAmount", new[] { typeof(string) });
            if (method == null || DisallowerField == null)
                throw new MissingMethodException("RecipeGoodDisallower.AllowedAmount or Inventory._goodDisallower");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(AttachedRoom), nameof(Postfix)));
        }

        private static void Postfix(object __instance, string goodId, ref int __result)
        {
            if (ByDisallower.Count == 0 || __result <= 0 || !ByDisallower.TryGetValue(__instance, out var entry)
                || !entry.Extra.TryGetValue(goodId, out var extra)) return;
            __result = AttachedRoomMath.WithRoom(__result, extra, Storable(entry.Inventory, goodId));
        }

        private static int Storable(Inventory inventory, string goodId)
        {
            if (inventory == null) return 0;
            foreach (var allowed in inventory.AllowedGoods)
            {
                if (allowed.StorableGood.GoodId == goodId) return allowed.Amount;
            }
            return 0;
        }
    }
}
