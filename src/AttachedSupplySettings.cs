using Timberborn.SettingsSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Global options of this mod, kept in the game's own settings store. Shown in the mod's own settings window
    /// (AttachedSupplySettingsWindow), not in a shared mod-settings list.
    /// </summary>
    public sealed class AttachedSupplySettings
    {
        private const string AttachKey = "LocalAI.AttachedSupply.AttachByDefault";
        private const string ShareKey = "LocalAI.AttachedSupply.ShareByDefault";
        private const string FastScanKey = "LocalAI.AttachedSupply.FastScan";
        private const string StaggerKey = "LocalAI.AttachedStorage.StaggerScan";
        private const string ThrottleKey = "LocalAI.AttachedStorage.ThrottlePanelSearch";
        private const string BatteryKey = "LocalAI.AttachedStorage.Batteries";
        private readonly ISettings _settings;
        // Read every tick by every storage, so kept here instead of asking the settings store each time.
        private bool? _attach, _share, _fastScan, _stagger, _throttle, _batteries;

        public AttachedSupplySettings(ISettings settings) => _settings = settings;

        /// <summary>Attach every base game storage that touches a building taking its goods, unless its own checkbox says no.</summary>
        public bool AttachByDefault
        {
            get => _attach ?? (_attach = _settings.GetSafeBool(AttachKey, false)).Value;
            set { _settings.SetBool(AttachKey, value); _attach = value; }
        }

        /// <summary>Default for every storage that touches a building and has no per-storage choice of its own.</summary>
        public bool ShareByDefault
        {
            get => _share ?? (_share = _settings.GetSafeBool(ShareKey, false)).Value;
            set { _settings.SetBool(ShareKey, value); _share = value; }
        }

        /// <summary>On (default): a storage looks at its neighbours only when something next to it is built, finished or
        /// removed, plus a slow safety check. Off: the 0.3.3 behaviour, a full look every 25 ticks.
        /// Covers base game storage and attached storages.</summary>
        public bool FastScan
        {
            get => _fastScan ?? (_fastScan = _settings.GetSafeBool(FastScanKey, true)).Value;
            set { _settings.SetBool(FastScanKey, value); _fastScan = value; }
        }

        /// <summary>On (default): attached storages start their 25-tick scan on different ticks, so they don't all scan in the
        /// same tick. Off: all start together (0.3.6 behaviour). Read when a storage is created, so it applies from the next load.</summary>
        public bool StaggerScan
        {
            get => _stagger ?? (_stagger = _settings.GetSafeBool(StaggerKey, true)).Value;
            set { _settings.SetBool(StaggerKey, value); _stagger = value; }
        }

        /// <summary>On (default): after the building window can't find a good's row, it searches again only when the amounts
        /// change or after a second. Off: it searches every frame (0.3.6 behaviour).</summary>
        public bool ThrottlePanelSearch
        {
            get => _throttle ?? (_throttle = _settings.GetSafeBool(ThrottleKey, true)).Value;
            set { _settings.SetBool(ThrottleKey, value); _throttle = value; }
        }

        /// <summary>On (default): emergency batteries feed their building. Off: they keep their charge and every building runs on
        /// the grid alone, as in the base game.</summary>
        public bool Batteries
        {
            get => _batteries ?? (_batteries = _settings.GetSafeBool(BatteryKey, true)).Value;
            set { _settings.SetBool(BatteryKey, value); _batteries = value; }
        }
    }
}
