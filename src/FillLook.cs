using System;
using System.Reflection;
using HarmonyLib;
using Timberborn.BaseComponentSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// The goods drawn in a storage (water level, log pile, boxes) follow the storage's own stock, which is empty while it is
    /// attached: its goods are kept in the building. This draws the storage's share of them instead.
    /// </summary>
    internal static class FillLook
    {
        private static Type _driver;
        private static FieldInfo _current;
        private static FieldInfo _good;
        private static MethodInfo _update;

        /// <summary>Also right after the game draws the storage's own stock: a good was picked, or its own stock changed.</summary>
        public static void Patch(Harmony harmony)
        {
            var driver = AccessTools.TypeByName("Timberborn.StockpileVisualization.StockpileVisualizers");
            var current = driver == null ? null : AccessTools.Field(driver, "_currentVisualizer");
            var good = driver == null ? null : AccessTools.Field(driver, "_currentGoodId");
            var update = current == null ? null : AccessTools.Method(current.FieldType, "UpdateAmount", new[] { typeof(int) });
            var picked = driver == null ? null : AccessTools.Method(driver, "SetCurrentVisualizer");
            var changed = driver == null ? null : AccessTools.Method(driver, "OnInventoryChanged");
            if (update == null || good == null || picked == null || changed == null) throw new MissingMemberException("StockpileVisualizers");
            var postfix = new HarmonyMethod(typeof(FillLook), nameof(Postfix));
            harmony.Patch(picked, postfix: postfix);
            harmony.Patch(changed, postfix: postfix);
            _current = current;
            _good = good;
            _update = update;
            _driver = driver;
        }

        /// <summary>The game's component that draws the goods of this storage; null when it draws none.</summary>
        public static object DriverOf(BaseComponent storage)
        {
            if (_driver == null) return null;
            foreach (var component in storage.AllComponents)
            {
                if (_driver.IsInstanceOfType(component)) return component;
            }
            return null;
        }

        /// <summary>The good the game shows in the storage: the picked one, or the old one until that is gone. Null: none yet.</summary>
        public static string GoodOf(object driver) => driver == null ? null : (string)_good.GetValue(driver);

        public static void Draw(object driver, int amount)
        {
            var visualizer = driver == null ? null : _current.GetValue(driver);
            if (visualizer != null) _update.Invoke(visualizer, new object[] { amount });
        }

        private static void Postfix(BaseComponent __instance)
        {
            var storage = __instance.GetComponent<AttachedStorage>();
            var supply = __instance.GetComponent<AttachedSupply>();
            if (storage != null && storage.IsAttachedType) storage.DrawStock(true);
            else if (supply != null) supply.DrawStock(true);
        }
    }
}
