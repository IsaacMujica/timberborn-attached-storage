using Timberborn.CoreUI;
using Timberborn.Localization;
using UnityEngine.UIElements;

namespace TimberbornAttachedStorage
{
    /// <summary>The mod's own settings window: a game dialog box holding the global options as game-styled checkboxes.</summary>
    public sealed class AttachedSupplySettingsWindow
    {
        private const string ToggleLayout = "Game/EntityPanel/HaulCandidateFragment";
        private readonly DialogBoxShower _dialogBoxShower;
        private readonly VisualElementLoader _loader;
        private readonly AttachedSupplySettings _settings;
        private readonly ILoc _loc;

        public AttachedSupplySettingsWindow(DialogBoxShower dialogBoxShower, VisualElementLoader loader,
            AttachedSupplySettings settings, ILoc loc)
        {
            _loc = loc;
            _dialogBoxShower = dialogBoxShower;
            _loader = loader;
            _settings = settings;
        }

        private void AddToggle(VisualElement content, string text, bool value, System.Action<bool> changed)
        {
            var row = _loader.LoadVisualElement(ToggleLayout);
            var toggle = row.Q<Toggle>("Toggle");
            toggle.text = text;
            toggle.SetValueWithoutNotify(value);
            toggle.RegisterValueChangedCallback(e => changed(e.newValue));
            content.Add(row);
        }

        public void Show()
        {
            var content = new VisualElement();
            AddToggle(content, _loc.T("AttachedStorage.SetAttach"), _settings.AttachByDefault, v => _settings.AttachByDefault = v);
            AddToggle(content, _loc.T("AttachedStorage.SetShare"), _settings.ShareByDefault, v => _settings.ShareByDefault = v);
            AddToggle(content, _loc.T("AttachedStorage.SetFastScan"), _settings.FastScan, v => _settings.FastScan = v);
            AddToggle(content, _loc.T("AttachedStorage.SetStagger"), _settings.StaggerScan, v => _settings.StaggerScan = v);
            AddToggle(content, _loc.T("AttachedStorage.SetThrottle"), _settings.ThrottlePanelSearch, v => _settings.ThrottlePanelSearch = v);
            AddToggle(content, _loc.T("AttachedStorage.SetBatteries"), _settings.Batteries, v => _settings.Batteries = v);
            _dialogBoxShower.Create()
                .SetMessage(_loc.T("AttachedStorage.Settings") + "\n\n" + _loc.T("AttachedStorage.SettingsText"))
                .AddContent(content)
                .SetConfirmButton(() => { }, _loc.T("AttachedStorage.Close"))
                .Show();
        }
    }
}
