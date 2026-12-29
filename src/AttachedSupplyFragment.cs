using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using UnityEngine.UIElements;

namespace TimberbornAttachedStorage
{
    /// <summary>Two checkboxes in the storage window, styled with the game's own hauling-priority toggle layout.</summary>
    public sealed class AttachedSupplyFragment : IEntityPanelFragment
    {
        private const string ToggleLayout = "Game/EntityPanel/HaulCandidateFragment";
        private const string ButtonLayout = "Game/EntityPanel/DebugButton";
        private readonly VisualElementLoader _loader;
        private readonly AttachedSupplySettingsWindow _settingsWindow;
        private readonly ILoc _loc;
        private VisualElement _root;
        private Toggle _supply;
        private Toggle _share;
        private AttachedSupply _component;

        public AttachedSupplyFragment(VisualElementLoader loader, AttachedSupplySettingsWindow settingsWindow, ILoc loc)
        {
            _loc = loc;
            _loader = loader;
            _settingsWindow = settingsWindow;
        }

        public VisualElement InitializeFragment()
        {
            _root = new VisualElement();
            _supply = AddToggle(v => _component?.SetSupply(v));
            _share = AddToggle(v => _component?.SetShare(v));
            var buttonRow = _loader.LoadVisualElement(ButtonLayout);
            // Fall back to a plain button if a game update changes the layout, so the panel still opens.
            var button = buttonRow.Q<Button>();
            if (button == null)
            {
                button = new Button();
                buttonRow = button;
            }
            button.text = _loc.T("AttachedStorage.Settings");
            button.clicked += _settingsWindow.Show;
            _root.Add(buttonRow);
            _root.ToggleDisplayStyle(false);
            return _root;
        }

        private Toggle AddToggle(System.Action<bool> changed)
        {
            var row = _loader.LoadVisualElement(ToggleLayout);
            var toggle = row.Q<Toggle>("Toggle");
            toggle.RegisterValueChangedCallback(e => changed(e.newValue));
            _root.Add(row);
            return toggle;
        }

        public void ShowFragment(BaseComponent entity)
        {
            _component = entity.GetComponent<AttachedSupply>();
            if (_component != null && _component.LeftToAttachedStorage) _component = null;
            _root.ToggleDisplayStyle(false);
            UpdateFragment();
        }

        public void ClearFragment()
        {
            _component = null;
            _root.ToggleDisplayStyle(false);
        }

        public void UpdateFragment()
        {
            if (_component == null) return;
            _component.SyncWindow();
            // Shown only when a touching building takes one of this storage's goods.
            _root.ToggleDisplayStyle(_component.HasMatchingBuilding);
            _supply.text = _loc.T("AttachedStorage.AttachBox")
                           + (_component.EntranceFaces ? " " + _loc.T("AttachedStorage.EntranceFaces") : "")
                           + (_component.AddsRoom ? ": " + _loc.T("AttachedStorage.AddedRoom", _component.ExtraCapacity) : _component.NeedsPick ? ": " + _loc.T("AttachedStorage.PickGood") : "")
                           + (_component.Shared ? ". " + _loc.T("AttachedStorage.NoteShared") : "")
                           + (_component.AddsRoom && _component.Supplying ? ". " + _loc.T("AttachedStorage.NoteSupply", _loc.T("StockpilePriority.Supply"), _loc.T("StockpilePriority.Empty")) : "");
            _supply.SetValueWithoutNotify(_component.SupplyEnabled);
            _share.text = _loc.T("AttachedStorage.ShareBox");
            _share.SetValueWithoutNotify(_component.Share);
        }
    }
}
