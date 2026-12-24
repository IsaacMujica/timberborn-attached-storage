using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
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
        private VisualElement _root;
        private Toggle _supply;
        private Toggle _share;
        private AttachedSupply _component;

        public AttachedSupplyFragment(VisualElementLoader loader, AttachedSupplySettingsWindow settingsWindow)
        {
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
            button.text = "Attached Storage settings";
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
            // Shown only when a touching building takes one of this storage's goods.
            _root.ToggleDisplayStyle(_component.HasMatchingBuilding);
            _supply.text = "Attach to touching building"
                           + (_component.EntranceFaces ? " (entrance faces it)" : "")
                           + (_component.AddsRoom ? ": +" + _component.ExtraCapacity + " capacity" : _component.NeedsPick ? ": pick a good" : "");
            _supply.SetValueWithoutNotify(_component.SupplyEnabled);
            _share.text = "Haulers can take goods from it";
            _share.SetValueWithoutNotify(_component.Share);
        }
    }
}
