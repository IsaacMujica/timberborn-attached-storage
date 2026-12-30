using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.CoreUI;
using Timberborn.ModManagerScene;
using Timberborn.Stockpiles;
using UnityEngine.UIElements;

namespace TimberbornAttachedStorage
{
    public sealed class AttachedStorageModStarter : IModStarter
    {
        internal const string HarmonyId = "LocalAI.TimberbornAttachedStorage";

        public void StartMod(IModEnvironment environment)
        {
            var harmony = new Harmony(HarmonyId);
            try
            {
                StorageBox.Patch(harmony);
            }
            catch (Exception e)
            {
                // Without it the box at the top of an attached storage's window stays at 0.
                UnityEngine.Debug.LogError("[AttachedStorage] Storage window patch failed; its amount stays at 0. " + e);
            }
            try
            {
                FillLook.Patch(harmony);
            }
            catch (Exception e)
            {
                // Without it an attached storage looks empty in the town, whatever it holds.
                UnityEngine.Debug.LogError("[AttachedStorage] Storage fill patch failed; attached storages look empty. " + e);
            }
            try
            {
                BatteryPower.Patch(harmony);
            }
            catch (Exception e)
            {
                // Without it an emergency battery does nothing and its building runs on the grid alone.
                UnityEngine.Debug.LogError("[AttachedStorage] Battery patch failed; emergency batteries do nothing. " + e);
            }
            try
            {
                harmony.PatchAll(typeof(AttachedStorageModStarter).Assembly);
            }
            catch (Exception e)
            {
                // Without the patch the good list shows every good; wrong picks are still undone by AttachedStorage.
                UnityEngine.Debug.LogError("[AttachedStorage] Good list patch failed; all goods stay listed. " + e);
            }
        }
    }

    /// <summary>
    /// The good list of an attached storage shows only the goods its building takes. The game builds the list rows
    /// lazily in StockpileGoodSelectionBoxItemsFactory.CreateItems (internal), so we patch that iterator's MoveNext.
    /// </summary>
    [HarmonyPatch]
    internal static class GoodSelectionFilter
    {
        // Set only while the game builds one row of an attached storage's list.
        private static IReadOnlyList<string> _current;

        private static MethodBase TargetMethod()
        {
            var factory = AccessTools.TypeByName("Timberborn.StockpilesUI.StockpileGoodSelectionBoxItemsFactory");
            foreach (var nested in factory.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (nested.Name.Contains("CreateItems")) return AccessTools.Method(nested, "MoveNext");
            }
            throw new MissingMethodException("StockpileGoodSelectionBoxItemsFactory.CreateItems iterator");
        }

        private static void Prefix(object __instance)
        {
            var stockpile = Traverse.Create(__instance).Field("stockpile").GetValue<Stockpile>();
            // Empty hides every good (the building uses none of them); null leaves the game's list alone.
            _current = stockpile?.GetComponent<AttachedStorage>()?.SelectableGoods;
        }

        private static void Postfix(object __instance, bool __result)
        {
            if (_current != null && __result) HideIfEmpty(Traverse.Create(__instance).Field("<>2__current").GetValue());
            _current = null;
        }

        private static Exception Finalizer(Exception __exception)
        {
            _current = null;
            return __exception;
        }

        // A goods group (row) with none of the building's goods is hidden too.
        private static void HideIfEmpty(object row)
        {
            if (row == null) return;
            foreach (var field in row.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (!(field.GetValue(row) is IList items) || !field.FieldType.IsGenericType) continue;
                foreach (var item in items)
                {
                    if (RootOf(item)?.style.display != DisplayStyle.None) return;
                }
                RootOf(row)?.ToggleDisplayStyle(false);
                return;
            }
        }

        private static VisualElement RootOf(object element) => Traverse.Create(element).Property("Root").GetValue<VisualElement>();

        [HarmonyPatch]
        internal static class ItemPatch
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method("Timberborn.StockpilesUI.GoodSelectionBoxItemFactory:CreateForGood");

            private static void Postfix(string __0, object __result)
            {
                if (_current == null || __result == null) return;
                for (var i = 0; i < _current.Count; i++)
                {
                    if (_current[i] == __0) return;
                }
                RootOf(__result)?.ToggleDisplayStyle(false);
            }
        }
    }
}
