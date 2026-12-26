using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Bindito.Core;
using Timberborn.BlueprintSystem;
using Timberborn.SingletonSystem;
using Timberborn.ToolButtonSystem;
using UnityEngine;
using UnityEngine.UIElements;

// Shared by our building mods: copy this file unchanged and embed ToolbarGroup.txt (made by toolbar_group.py) with
//   <EmbeddedResource Include="ToolbarGroup.txt" LogicalName="ToolbarGroup.txt" />
namespace OwnToolbarGroup
{
    /// <summary>Gives the mod's buildings a toolbar group of their own. With Better Toolbar installed they stay in the
    /// game's groups, as their blueprints say, because its filters already set them apart there.</summary>
    internal sealed class ToolbarGroupModifier : IBlueprintModifierProvider
    {
        private const string Extension = ".blueprint";

        private readonly Dictionary<string, string> _modifiers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public ToolbarGroupModifier()
        {
            if (!HasBetterToolbar()) ReadBuildings();
        }

        public string ModifierName => typeof(ToolbarGroupModifier).Assembly.GetName().Name + " toolbar group";

        public IEnumerable<string> GetModifiers(string blueprintPath)
        {
            if (blueprintPath != null && _modifiers.TryGetValue(BuildingName(blueprintPath), out var modifier))
                yield return modifier;
        }

        // "[Group id]" starts a group; the building names after it are in toolbar order. "[Group id] 500" gives the
        // first one order 500, for an add-on whose buildings follow those of another mod in the same group.
        private void ReadBuildings()
        {
            using var stream = typeof(ToolbarGroupModifier).Assembly.GetManifestResourceStream("ToolbarGroup.txt")
                ?? throw new InvalidOperationException("ToolbarGroup.txt is not embedded in " + typeof(ToolbarGroupModifier).Assembly.GetName().Name);
            using var reader = new StreamReader(stream);
            string group = null;
            var order = 10;
            while (reader.ReadLine() is { } line)
            {
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    var end = line.IndexOf(']');
                    group = line.Substring(1, end - 1);
                    if (end + 1 < line.Length) order = int.Parse(line.Substring(end + 1), CultureInfo.InvariantCulture);
                    continue;
                }

                _modifiers[line] = $"{{\"PlaceableBlockObjectSpec\":{{\"ToolGroupId\":\"{group}\",\"ToolOrder\":{order}}}}}";
                order += 10;
            }
        }

        // The game passes lower-case paths such as buildings/storage/supplytank/supplytank.folktails.blueprint.
        private static string BuildingName(string path)
        {
            var name = path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            var end = name.IndexOf(Extension, StringComparison.OrdinalIgnoreCase);
            return end < 0 ? name : name.Substring(0, end);
        }

        // By the type that reads the filters, so an old version without them doesn't count.
        internal static bool HasBetterToolbar()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name == "TimberbornBetterToolbar")
                    return assembly.GetType("TimberbornBetterToolbar.ToolbarSubgroupSpec") != null;
            }

            return false;
        }
    }

    /// <summary>Puts the group buttons of the game's main bar on two or more even rows when one row is wider than the
    /// screen, folds the tools left of them too where that saves a row, and keeps an open group inside the screen. A bar
    /// that fits doesn't change. Each of our mods carries this; the first one to run acts for all.</summary>
    internal sealed class MainBarSecondRow : IPostLoadableSingleton
    {
        private const string DoneClass = "own-toolbar-group--second-row";
        private const int MaxReports = 6;

        private readonly ToolButtonService _toolButtonService;
        private VisualElement _screen;
        private VisualElement _bar;
        private VisualElement _groups;
        private VisualElement _tools;
        private VisualElement _openGroups;
        private float _groupsWidth;
        private float _toolsWidth;
        private float _openGroupWidth;
        private float _fittedScreen;
        private (int, int, int) _fittedButtons;
        private string _fit;
        private string _lastReport;
        private int _reports;

        public MainBarSecondRow(ToolButtonService toolButtonService) => _toolButtonService = toolButtonService;

        private static string ModName => typeof(MainBarSecondRow).Assembly.GetName().Name;

        public void PostLoad()
        {
            if (ToolbarGroupModifier.HasBetterToolbar()) return;

            var panel = FindBottomBar();
            _screen = panel?.parent;
            _bar = panel?.Q<VisualElement>("MainSection");
            _groups = _bar?.Q<VisualElement>("MiddleSection");
            _tools = _bar?.Q<VisualElement>("LeftSection");
            _openGroups = panel?.Q<VisualElement>("SubSection");
            if (_screen == null || _groups == null || _tools == null || _openGroups == null)
            {
                Debug.LogWarning(ModName + ": the main bar was not found, so it stays on one row.");
                return;
            }

            // The mark is on the bar itself: the game builds a new bar with every load, but keeps the screen it stands on.
            if (_bar.ClassListContains(DoneClass)) return;
            _bar.AddToClassList(DoneClass);
            Debug.Log(ModName + ": the main bar may use a second row.");

            // Sizes are known after the first layout, and change with the UI scale, the window and developer mode.
            _screen.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
            _bar.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
        }

        /// <summary>The fewest rows in which everything fits, with the group buttons and the tools for each row. The tools
        /// stay on one row unless folding them saves a row.</summary>
        internal static (int Rows, int Groups, int Tools) Fit(int groups, float groupWidth, int tools, float toolWidth, float available)
        {
            for (var rows = 1; rows < groups; rows++)
            {
                var perRow = PerRow(groups, rows);
                if (perRow * groupWidth + tools * toolWidth <= available + 0.5f) return (rows, perRow, tools);

                var toolsPerRow = PerRow(tools, rows);
                if (rows > 1 && RowWidth(perRow, groupWidth) + RowWidth(toolsPerRow, toolWidth) <= available) return (rows, perRow, toolsPerRow);
            }

            return (groups, 1, PerRow(tools, groups));
        }

        private static int PerRow(int buttons, int rows) => (buttons + rows - 1) / rows;

        // Half a button of slack, so that rounding never drops the last button of a full row.
        private static float RowWidth(int perRow, float buttonWidth) => perRow == 0 ? 0 : (perRow + 0.5f) * buttonWidth;

        // The main menu has a "BottomBar" too, so start from a button and go up.
        private VisualElement FindBottomBar()
        {
            foreach (var button in _toolButtonService.ToolButtons)
                for (var element = button.Root; element != null; element = element.parent)
                    if (element.name == "BottomBar") return element;

            return null;
        }

        private void Arrange()
        {
            var screenWidth = _screen.layout.width;
            if (!(screenWidth > 1) || !(_bar.layout.width > 1)) return;

            KeepOpenGroupsInside(screenWidth);

            var (groups, groupWidth) = Measure(_groups);
            var (tools, toolWidth) = Measure(_tools);
            if (groups == 0) return;

            var others = 0;
            var available = screenWidth - Outside(_groups) - Outside(_tools);
            foreach (var section in _bar.Children())
            {
                if (section == _groups || section == _tools) continue;
                others += Measure(section).Buttons;
                available -= section.layout.width + Outside(section);
            }

            // Sizes are rounded by where the bar stands, and the bar moves when its width changes. Fitting it again for
            // that alone could go on forever and make the bar shake.
            if (Math.Abs(screenWidth - _fittedScreen) <= 1.5f && _fittedButtons == (groups, tools, others))
            {
                Report(groups, tools);
                return;
            }

            _fittedScreen = screenWidth;
            _fittedButtons = (groups, tools, others);

            var fit = Fit(groups, groupWidth, tools, toolWidth, available);
            var toolsWidth = fit.Tools == tools ? 0 : RowWidth(fit.Tools, toolWidth);
            var room = available - (toolsWidth > 0 ? toolsWidth : tools * toolWidth);
            Fold(_tools, toolsWidth, ref _toolsWidth);
            Fold(_groups, fit.Rows == 1 ? 0 : Math.Min(room, RowWidth(fit.Groups, groupWidth)), ref _groupsWidth);
            _fit = FormattableString.Invariant($"buttons of {groupWidth:0.#}, room {available:0}: {fit.Rows} rows of {fit.Groups} and {fit.Tools}");
            Report(groups, tools);
        }

        // A group that is open while the UI scale goes up would keep its old width and run off the screen.
        private void KeepOpenGroupsInside(float screenWidth)
        {
            if (Math.Abs(screenWidth - _openGroupWidth) <= 0.5f) return;

            _openGroupWidth = screenWidth;
            foreach (var group in _openGroups.Children()) group.style.maxWidth = screenWidth;
        }

        private static (int Buttons, float Width) Measure(VisualElement section)
        {
            var buttons = 0;
            var width = 0f;
            foreach (var button in section.Children())
            {
                if (!(button.layout.width > 1)) continue;
                buttons++;
                width = Math.Max(width, button.layout.width);
            }

            return (buttons, width);
        }

        // Width 0 puts the section back on one row. An own width, because letting the row shrink had no effect in the game.
        private static void Fold(VisualElement section, float width, ref float current)
        {
            if (Math.Abs(width - current) <= 0.5f) return;

            current = width;
            var style = section.style;
            var oneRow = width <= 0;
            style.flexWrap = oneRow ? new StyleEnum<Wrap>(StyleKeyword.Null) : Wrap.Wrap;
            style.width = oneRow ? new StyleLength(StyleKeyword.Null) : width;
            style.flexShrink = oneRow ? new StyleFloat(StyleKeyword.Null) : 0;
            style.justifyContent = oneRow ? new StyleEnum<Justify>(StyleKeyword.Null) : Justify.Center;
        }

        private static float Outside(VisualElement element) => element.resolvedStyle.marginLeft + element.resolvedStyle.marginRight;

        private void Report(int groups, int tools)
        {
            if (_reports >= MaxReports) return;

            var report = FormattableString.Invariant(
                $"{ModName}: main bar {_bar.layout.width:0} x {_bar.layout.height:0} at {_bar.worldBound.x:0}, screen {_screen.layout.width:0}; {groups} groups and {tools} tools, {_fit}; widths set {_groupsWidth:0} and {_toolsWidth:0}.");
            if (report == _lastReport) return;

            _lastReport = report;
            _reports++;
            Debug.Log(report);
        }
    }

    [Context("Game")]
    internal sealed class ToolbarGroupConfigurator : Configurator
    {
        protected override void Configure()
        {
            MultiBind<IBlueprintModifierProvider>().To<ToolbarGroupModifier>().AsSingleton();
            Bind<MainBarSecondRow>().AsSingleton();
        }
    }
}
