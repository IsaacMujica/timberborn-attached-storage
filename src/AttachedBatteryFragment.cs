using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using Timberborn.MechanicalSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornAttachedStorage
{
    /// <summary>The emergency battery's charge and state, in its own window and in the window of the building it feeds.</summary>
    public sealed class AttachedBatteryFragment : IEntityPanelFragment
    {
        private const string ToggleLayout = "Game/EntityPanel/HaulCandidateFragment";
        private readonly VisualElementLoader _loader;
        private readonly ILoc _loc;
        private VisualElement _root;
        private VisualElement _switchRow;
        private Label _text;
        private Toggle _emergency;
        private AttachedBattery _own;
        private MechanicalNode _host;

        public AttachedBatteryFragment(VisualElementLoader loader, ILoc loc)
        {
            _loader = loader;
            _loc = loc;
        }

        public VisualElement InitializeFragment()
        {
            _root = new VisualElement();
            _text = new Label();
            _text.AddToClassList("entity-panel__text");
            _text.style.whiteSpace = WhiteSpace.Normal;
            _root.Add(_text);
            _switchRow = _loader.LoadVisualElement(ToggleLayout);
            _emergency = _switchRow.Q<Toggle>("Toggle");
            _emergency.text = _loc.T("AttachedStorage.BatteryEmergency");
            _emergency.RegisterValueChangedCallback(e => { if (_own != null) _own.EmergencyOnly = e.newValue; });
            _root.Add(_switchRow);
            _root.ToggleDisplayStyle(false);
            return _root;
        }

        public void ShowFragment(BaseComponent entity)
        {
            _own = entity.GetComponent<AttachedBattery>();
            _host = _own == null ? entity.GetComponent<MechanicalNode>() : null;
            UpdateFragment();
        }

        public void ClearFragment()
        {
            _own = null;
            _host = null;
            _root.ToggleDisplayStyle(false);
        }

        public void UpdateFragment()
        {
            var battery = _own ?? BatteryPower.Of(_host);
            _root.ToggleDisplayStyle(battery != null && battery.IsFinished);
            if (battery == null || !battery.IsFinished) return;
            _switchRow.ToggleDisplayStyle(_own != null);
            _emergency.SetValueWithoutNotify(battery.EmergencyOnly);
            _text.text = _loc.T("AttachedStorage.BatteryCharge", Mathf.FloorToInt(battery.Charge), battery.Capacity)
                         + (battery.Host == null ? "" : "\n" + _loc.T("AttachedStorage.BatteryHours", battery.HoursWithoutPower.ToString("0.0")))
                         + "\n" + State(battery);
        }

        private string State(AttachedBattery battery)
        {
            var key = battery.State;
            if (key == "AttachedStorage.BatteryGiving") return _loc.T(key, Mathf.RoundToInt(battery.Share * 100f));
            return key == "AttachedStorage.BatteryRecharging" ? _loc.T(key, battery.Recharging) : _loc.T(key);
        }
    }
}
