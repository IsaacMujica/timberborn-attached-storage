using Timberborn.CoreUI;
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

        public AttachedSupplySettingsWindow(DialogBoxShower dialogBoxShower, VisualElementLoader loader,
            AttachedSupplySettings settings)
        {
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
            AddToggle(content, "Attach storage to touching buildings", _settings.AttachByDefault, v => _settings.AttachByDefault = v);
            AddToggle(content, "Haulers can take goods from attached storage", _settings.ShareByDefault, v => _settings.ShareByDefault = v);
            AddToggle(content, "Fast neighbour check (look only when a building next to it changes)", _settings.FastScan, v => _settings.FastScan = v);
            AddToggle(content, "Spread attached storage checks over ticks (from the next load)", _settings.StaggerScan, v => _settings.StaggerScan = v);
            AddToggle(content, "Building window: retry a missing row at most once a second", _settings.ThrottlePanelSearch, v => _settings.ThrottlePanelSearch = v);
            _dialogBoxShower.Create()
                .SetMessage("Attached Storage settings\n\nDefaults for every base game storage that touches a building "
                    + "taking its goods. A storage whose entrance faces the building always attaches. Haulers off: "
                    + "they still fill the storage, but its goods stay for the building. A storage's own checkboxes "
                    + "override these defaults.")
                .AddContent(content)
                .SetConfirmButton(() => { }, "Close")
                .Show();
        }
    }
}
