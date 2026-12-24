using System;
using HarmonyLib;
using Timberborn.InventorySystem;
using UnityEngine.UIElements;
using ProgressBar = Timberborn.CoreUI.ProgressBar;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// The game's storage box ("0 / 270") counts only goods in the storage itself, but an attached storage's goods are kept
    /// in its building. This writes the storage's share of them into that box right after the game fills it.
    /// </summary>
    internal static class StorageBox
    {
        public static void Patch(Harmony harmony)
        {
            var type = AccessTools.TypeByName("Timberborn.StockpilesUI.StockpileInventoryFragment");
            var method = type == null ? null : AccessTools.Method(type, "UpdateFragment");
            if (method == null) throw new MissingMethodException("StockpileInventoryFragment.UpdateFragment");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(StorageBox), nameof(Postfix)));
        }

        private static void Postfix(Inventory ____inventory, Label ____capacityAmount, ProgressBar ____progressBar)
        {
            if (!____inventory) return;
            var capacity = ____inventory.Capacity;
            if (capacity <= 0) return;
            var storage = ____inventory.GetComponent<AttachedStorage>();
            var supply = ____inventory.GetComponent<AttachedSupply>();
            int shown;
            if (storage != null && storage.IsAttachedType) shown = storage.ShownStock;
            else if (supply != null && supply.AddsRoom) shown = supply.ShownStock;
            else return;
            ____capacityAmount.text = shown.ToString();
            ____progressBar.SetProgress((float)shown / capacity);
        }
    }
}
