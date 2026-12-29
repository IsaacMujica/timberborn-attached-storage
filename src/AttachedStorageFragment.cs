using System.Collections.Generic;
using Timberborn.BaseComponentSystem;
using Timberborn.Localization;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using Timberborn.Goods;
using Timberborn.GoodsUI;
using Timberborn.InventorySystem;
using UnityEngine.UIElements;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Building window: the game's own row for a good keeps showing only the building's base amount
    /// (e.g. "Water 31 / 31"); right under it comes one row per attached storage ("Valve cistern (1x1x2) 65 / 100") and a total row
    /// ("Total 96 / 131"). The base fills first, then each storage in order. A storage shared with other buildings
    /// shows the room they leave for this one.
    /// On the storage's own window it says what it does.
    /// </summary>
    public sealed class AttachedStorageFragment : IEntityPanelFragment
    {
        private const string RowLayout = "Game/EntityPanel/InventoryInformationalRow";
        private readonly VisualElementLoader _loader;
        private readonly AttachedStorageRegistry _registry;
        private readonly AttachedSupplySettings _settings;
        private readonly Dictionary<string, GoodRows> _goods = new Dictionary<string, GoodRows>();
        private readonly List<IAttachedPart> _storages = new List<IAttachedPart>();
        private VisualElement _root;
        private Row _storageNote;
        private readonly ILoc _loc;
        private readonly IGoodService _goodService;
        private readonly GoodDescriber _goodDescriber;
        private const float NameWidth = 150f; // of .inventory-row-informational__name in the game's style
        private float _nameCut;
        private ScrollView _scroll;
        private Toggle _outputToggle;
        private VisualElement _outputRow;
        private Inventories _host;
        private AttachedStorage _storage;

        public AttachedStorageFragment(VisualElementLoader loader, AttachedStorageRegistry registry, AttachedSupplySettings settings, ILoc loc, IGoodService goodService,
            GoodDescriber goodDescriber)
        {
            _goodDescriber = goodDescriber;
            _goodService = goodService;
            _loc = loc;
            _settings = settings;
            _loader = loader;
            _registry = registry;
        }

        public VisualElement InitializeFragment()
        {
            _root = new VisualElement();
            _storageNote = NewRow();
            // The stock green sub-box (as the hauling checkbox) so the panel's light text reads on a dark background.
            var noteBox = _loader.LoadVisualElement("Game/EntityPanel/HaulCandidateFragment");
            noteBox.Q<Toggle>("Toggle")?.RemoveFromHierarchy();
            noteBox.Add(_storageNote.Root);
            _root.Add(noteBox);
            // The game's hauling-priority checkbox layout, as in the base game storage window.
            var toggleRow = _outputRow = _loader.LoadVisualElement("Game/EntityPanel/HaulCandidateFragment");
            _outputToggle = toggleRow.Q<Toggle>("Toggle");
            _outputToggle.text = _loc.T("AttachedStorage.OutputBox");
            _outputToggle.RegisterValueChangedCallback(e => _storage?.SetOutput(e.newValue));
            _root.Add(toggleRow);
            _root.ToggleDisplayStyle(false);
            return _root;
        }

        public void ShowFragment(BaseComponent entity)
        {
            var own = entity.GetComponent<AttachedStorage>();
            _storage = own != null && own.IsAttachedType ? own : null;
            _host = own == null ? entity.GetComponent<Inventories>() : null;
            UpdateFragment();
        }

        private string Note(AttachedStorage storage) =>
            storage.Shared ? RoomNote(storage) + " " + _loc.T("AttachedStorage.NoteShared") : RoomNote(storage);

        private string RoomNote(AttachedStorage storage)
        {
            if (storage.Emptying) return _loc.T("AttachedStorage.NoteEmptying");
            if (storage.WrongSide) return _loc.T("AttachedStorage.WrongSide");
            var waiting = storage.WaitingNote;
            if (waiting != null) return _loc.T(waiting);
            if (storage.NeedsPick) return _loc.T("AttachedStorage.NotePick", storage.Capacity);
            if (storage.Supplying) return _loc.T("AttachedStorage.NoteSupply", _loc.T("StockpilePriority.Supply"), _loc.T("StockpilePriority.Empty"));
            if (storage.PickedGood == null) return _loc.T("AttachedStorage.NoteAny", storage.Capacity);
            var good = _goodService.GetGood(storage.PickedGood).PluralDisplayName.Value;
            if (storage.Idle) return _loc.T("AttachedStorage.NoteIdle", good);
            return _loc.T(storage.Output ? "AttachedStorage.NoteOutput" : "AttachedStorage.NoteInput", storage.Capacity, good);
        }

        // The game's scrollbar lies over the end of the rows; while it shows, keep that much room free on the right. The
        // columns of a goods row have fixed widths, so there the name gives up what the last number needs.
        private void KeepClearOfScrollbar(ScrollView scroll, Label lastNumber = null)
        {
            if (_scroll != scroll) _nameCut = 0f;
            if (_scroll != scroll && _scroll != null) _scroll.contentContainer.style.paddingRight = StyleKeyword.Null;
            _scroll = scroll;
            if (scroll == null) return;
            var bar = scroll.verticalScroller;
            var covered = bar.resolvedStyle.display == DisplayStyle.None
                ? 0f : scroll.contentContainer.worldBound.xMax - bar.worldBound.xMin;
            scroll.contentContainer.style.paddingRight = covered > 0f ? covered : 0f;
            var over = lastNumber == null ? 0f : lastNumber.worldBound.xMax - bar.worldBound.xMin;
            if (bar.resolvedStyle.display == DisplayStyle.None) _nameCut = 0f;
            else if (!float.IsNaN(over)) _nameCut = UnityEngine.Mathf.Clamp(_nameCut + over, 0f, 50f); // NaN: no layout yet
            var width = _nameCut > 0f ? new StyleLength(NameWidth - _nameCut) : new StyleLength(StyleKeyword.Null);
            foreach (var name in scroll.Query<Label>(className: "inventory-row-informational__name").ToList())
            {
                name.style.minWidth = width;
                name.style.maxWidth = width;
            }
        }

        public void ClearFragment()
        {
            KeepClearOfScrollbar(null);
            _host = null;
            _storage = null;
            foreach (var rows in _goods.Values) rows.Hide();
            _root.ToggleDisplayStyle(false);
        }

        public void UpdateFragment()
        {
            if (_storage != null)
            {
                _storage.SyncWindow();
                _storageNote.Set(Note(_storage), "");
                _outputRow.ToggleDisplayStyle(_storage.CanOutput);
                _outputToggle.SetValueWithoutNotify(_storage.Output);
                _root.ToggleDisplayStyle(true);
                return;
            }
            _root.ToggleDisplayStyle(false);
            foreach (var rows in _goods.Values) rows.Used = false;
            if (_host != null)
            {
                foreach (var inventory in _host.EnabledInventories) ShowGoods(inventory);
            }
            ScrollView scroll = null;
            Label lastNumber = null;
            foreach (var rows in _goods.Values)
            {
                if (!rows.Used) rows.Hide();
                else if (scroll == null)
                {
                    scroll = rows.Scroll;
                    lastNumber = rows.LastNumber;
                }
            }
            KeepClearOfScrollbar(scroll, lastNumber);
        }

        private void ShowGoods(Inventory host)
        {
            var storages = _registry.For(host);
            if (storages.Count == 0) return;
            foreach (var allowed in host.AllowedGoods)
            {
                var good = allowed.StorableGood.GoodId;
                _storages.Clear();
                var extra = 0;
                foreach (var storage in storages)
                {
                    if (!AttachedStorageRegistry.Adds(storage, host, good)) continue;
                    _storages.Add(storage);
                    extra += AttachedStorageRegistry.AmountAdded(storage, host, good);
                }
                if (_storages.Count == 0) continue;
                var stock = host.AmountInStock(good);
                var total = host.LimitedAmount(good);
                var baseLimit = AttachedRoomMath.BaseLimit(total, extra);
                if (!_goods.TryGetValue(good, out var rows)) _goods[good] = rows = new GoodRows(this, _goodDescriber.GetDescribedGood(good).DisplayName);
                rows.Used = true;
                // The game's row shows "stock / total"; we make it the building's own part and put our rows under it.
                if (!rows.Attach(_root, stock, total, baseLimit)) continue;
                var i = 0;
                foreach (var storage in _storages)
                {
                    var cap = AttachedStorageRegistry.AmountAdded(storage, host, good);
                    rows.Line(i++).Set(storage.Shared ? _loc.T("AttachedStorage.SharedRow", storage.RowLabel) : storage.RowLabel, _registry.Held(host, storage, good) + " / " + cap);
                }
                rows.Line(i++).Set(_loc.T("AttachedStorage.Total"), stock + " / " + UnityEngine.Mathf.Max(total, extra));
                rows.HideFrom(i);
            }
        }

        private Row NewRow()
        {
            var root = _loader.LoadVisualElement(RowLayout);
            var labels = root.Query<Label>().ToList();
            var text = root.Q<Label>("Text") ?? (labels.Count > 0 ? labels[0] : null);
            if (text == null)
            {
                text = new Label();
                root = text;
            }
            Label amount = null;
            foreach (var other in labels)
            {
                if (other == text) continue;
                if (amount == null) amount = other;
                else other.ToggleDisplayStyle(false); // the layout's own "/" and total labels
            }
            return new Row(root, text, amount);
        }

        private sealed class Row
        {
            public readonly VisualElement Root;
            private readonly Label _text;
            private readonly Label _amount;
            private readonly Label _total;

            public Row(VisualElement root, Label text, Label amount, Label total = null)
            {
                Root = root;
                _text = text;
                _amount = amount;
                _total = total;
            }

            public void Set(string text, string amount)
            {
                _text.text = amount.Length > 0 && _amount == null ? text + "  " + amount : text;
                var cut = amount.IndexOf(" / ", System.StringComparison.Ordinal);
                if (_total != null && cut >= 0)
                {
                    _amount.text = amount.Substring(0, cut);
                    _total.text = amount.Substring(cut + 3);
                }
                else if (_amount != null) _amount.text = amount;
                Root.ToggleDisplayStyle(true);
            }
        }

        /// <summary>Our rows for one good, placed right under the game's own row for that good.</summary>
        private sealed class GoodRows
        {
            private const string OwnRowName = "AttachedStorageRow";
            private readonly AttachedStorageFragment _owner;
            private readonly string _goodName;
            private readonly VisualElement _container = new VisualElement();
            private readonly List<Row> _lines = new List<Row>();
            // The game's amount: one label "31 / 31", or three labels "31" "/" "31" (then _total is the last one).
            private Label _stock;
            private Label _total;
            private VisualElement _gameRow;
            private string _written;
            public bool Used;
            public Label LastNumber => _total ?? _stock;
            public ScrollView Scroll => _gameRow?.GetFirstAncestorOfType<ScrollView>();

            private string _wantStock;
            private string _wantTotal;

            public GoodRows(AttachedStorageFragment owner, string goodName)
            {
                _goodName = goodName;
                _owner = owner;
                // The game rewrites its amount every frame; the panel scheduler runs after that, so our base text wins.
                _container.schedule.Execute(Rewrite).Every(0);
            }

            private void Rewrite()
            {
                if (_stock == null) return;
                if (_stock.text != _wantStock) _stock.text = _wantStock;
                if (_total != null && _total.text != _wantTotal) _total.text = _wantTotal;
            }

            public Row Line(int index)
            {
                while (_lines.Count <= index)
                {
                    var row = _gameRow != null ? CopyStyle(_gameRow, _stock, _total ?? _stock) : _owner.NewRow();
                    _container.Add(row.Root);
                    _lines.Add(row);
                }
                return _lines[index];
            }

            // A copy of the game's own good row (same elements, classes and icons), so ours look like "Extract 10 / 10".
            // Only the good's icon and the texts stay visible; status marks and buttons keep their space but are hidden.
            private static Row CopyStyle(VisualElement gameRow, Label gameAmount, Label gameAmountEnd)
            {
                var copies = new Dictionary<VisualElement, VisualElement>();
                var root = Clone(gameRow, copies);
                Label gameName = null;
                foreach (var label in gameRow.Query<Label>().ToList())
                {
                    if (IsName(label)) { gameName = label; break; }
                }
                var text = gameName != null ? (Label)copies[gameName] : new Label();
                var amount = (Label)copies[gameAmount];
                var total = gameAmountEnd != gameAmount ? (Label)copies[gameAmountEnd] : null;
                var keep = new HashSet<VisualElement> { text, amount };
                if (total != null)
                {
                    keep.Add(total);
                    total.style.display = DisplayStyle.Flex; // hidden in the game's row of a good outside the recipe
                    foreach (var sibling in gameAmount.parent.Children())
                    {
                        if (!(sibling is Label slash) || slash.text != "/") continue;
                        keep.Add(copies[slash]);
                        copies[slash].style.display = DisplayStyle.Flex;
                    }
                }
                // The good's icon: the last leaf with a picture before the name.
                VisualElement icon = null;
                var leaves = new List<VisualElement>();
                Leaves(gameRow, leaves);
                foreach (var leaf in leaves)
                {
                    if (leaf == gameName) break;
                    if (HasPicture(leaf)) icon = leaf;
                }
                if (icon != null) keep.Add(copies[icon]);
                foreach (var leaf in leaves)
                {
                    var copy = copies[leaf];
                    if (!keep.Contains(copy)) copy.style.visibility = Visibility.Hidden;
                }
                root.name = OwnRowName; // the search for the game's rows skips ours
                return new Row(root, text, amount, total);
            }

            private static VisualElement Clone(VisualElement source, Dictionary<VisualElement, VisualElement> copies)
            {
                VisualElement copy;
                if (source is Label label) copy = new Label(label.text);
                else if (source is Image image) copy = new Image { image = image.image, sprite = image.sprite, vectorImage = image.vectorImage, tintColor = image.tintColor };
                else copy = new VisualElement();
                copy.name = source.name;
                foreach (var c in source.GetClasses()) copy.AddToClassList(c);
                copy.pickingMode = PickingMode.Ignore;
                var style = source.resolvedStyle;
                if (style.display == DisplayStyle.None) copy.style.display = DisplayStyle.None;
                if (style.backgroundImage.texture != null || style.backgroundImage.sprite != null || style.backgroundImage.vectorImage != null)
                {
                    copy.style.backgroundImage = new StyleBackground(style.backgroundImage);
                    copy.style.unityBackgroundImageTintColor = style.unityBackgroundImageTintColor;
                }
                copies[source] = copy;
                foreach (var child in source.Children()) copy.Add(Clone(child, copies));
                return copy;
            }

            private static void Leaves(VisualElement element, List<VisualElement> leaves)
            {
                if (element.childCount == 0) { leaves.Add(element); return; }
                foreach (var child in element.Children()) Leaves(child, leaves);
            }

            private static bool HasPicture(VisualElement element)
            {
                if (element.resolvedStyle.display == DisplayStyle.None || element.resolvedStyle.visibility == Visibility.Hidden) return false;
                if (element is Image image && (image.image != null || image.sprite != null || image.vectorImage != null)) return true;
                var background = element.resolvedStyle.backgroundImage;
                return background.texture != null || background.sprite != null || background.vectorImage != null;
            }

            public void HideFrom(int index)
            {
                for (var i = index; i < _lines.Count; i++) _lines[i].Root.ToggleDisplayStyle(false);
            }

            /// <summary>Finds the game's amount (showing stock / total, or our last text), makes it the base part, puts our rows under its row.</summary>
            public bool Attach(VisualElement fragmentRoot, int stock, int total, int baseLimit)
            {
                if (!StillOurs(stock, total))
                {
                    _stock = _total = null;
                    // The game may show its row only after us in the first frame, so the first misses retry at once. After
                    // that, search the panel again only when the amounts change or a second has passed.
                    var key = stock + " / " + total;
                    var now = UnityEngine.Time.unscaledTime;
                    if (_owner._settings.ThrottlePanelSearch && key == _missKey && now < _missUntil) return false;
                    if (!Find(fragmentRoot, stock, total)) { Hide(); _misses = key == _missKey ? _misses + 1 : 1; _missUntil = _misses < 4 ? now : now + 1f; _missKey = key; return false; }
                    _missKey = null;
                    _gameRow = RowOf(fragmentRoot, _stock);
                }
                var baseStock = UnityEngine.Mathf.Clamp(stock, 0, baseLimit);
                if (_total == null) { _wantStock = _written = baseStock + " / " + baseLimit; _wantTotal = null; }
                else { _wantStock = baseStock.ToString(); _wantTotal = _written = baseLimit.ToString(); }
                Rewrite();
                var list = _gameRow?.parent;
                if (list == null) { Hide(); return false; }
                var at = list.IndexOf(_gameRow) + 1;
                if (_container.parent != list || list.IndexOf(_container) != at) list.Insert(at, _container);
                _container.ToggleDisplayStyle(true);
                return true;
            }

            private bool StillOurs(int stock, int total)
            {
                if (_stock == null || _stock.panel == null) return false;
                // The game hides a good the building neither has nor uses now (another recipe's), so ours go too.
                if (_gameRow != null && _gameRow.resolvedStyle.display == DisplayStyle.None) return false;
                if (_total == null) return _stock.text == stock + " / " + total || _stock.text == _written;
                return _total.text == total.ToString() || _total.text == _written;
            }

            public void Hide()
            {
                _container.ToggleDisplayStyle(false);
                _container.RemoveFromHierarchy();
                _stock = _total = null;
                _gameRow = null;
                _wantStock = _wantTotal = null;
            }

            private string _missKey;
            private int _misses;
            private float _missUntil;
            private static int _missLogs; // the first few misses only, so the log stays small

            // Closed windows stay in the panel with their old texts, so only what is shown counts.
            private static bool IsShown(VisualElement element)
            {
                for (var e = element; e != null; e = e.parent)
                {
                    if (e.resolvedStyle.display == DisplayStyle.None || e.name == OwnRowName) return false;
                }
                return true;
            }

            // The game's row by the good's name; by its amounts only in a window without such rows.
            private bool Find(VisualElement fragmentRoot, int stock, int total)
            {
                var top = fragmentRoot;
                while (top.parent != null) top = top.parent;
                VisualElement withoutLimit = null;
                var gameRows = false;
                foreach (var row in top.Query<VisualElement>("InventoryInformationalRow").ToList())
                {
                    if (!IsShown(row)) continue;
                    gameRows = true;
                    if (row.Q<Label>("Name")?.text != _goodName) continue;
                    var limit = row.Q<Label>("Limit");
                    if (limit == null) continue;
                    if (!IsShown(limit))
                    {
                        if (withoutLimit == null) withoutLimit = row;
                        continue;
                    }
                    _stock = row.Q<Label>("Amount");
                    _total = limit;
                    return true;
                }
                // A good outside the recipe the window shows: its amount stands alone. It becomes the building's own part and our
                // rows come under it, so every attached storage is listed, also those for the building's other recipes.
                if (withoutLimit != null)
                {
                    _stock = withoutLimit.Q<Label>("Amount");
                    _total = withoutLimit.Q<Label>("Limit");
                    return true;
                }
                if (gameRows) return false; // another good's row may show the same amounts
                var labels = top.Query<Label>().ToList();
                var one = stock + " / " + total;
                foreach (var label in labels)
                {
                    if (label.text == one && IsShown(label)) { _stock = label; return true; }
                }
                foreach (var label in labels)
                {
                    if (label.text != "/" || label.parent == null || !IsShown(label)) continue;
                    var siblings = label.parent.Children();
                    Label before = null, after = null;
                    VisualElement last = null;
                    foreach (var child in siblings)
                    {
                        if (child == label) { before = last as Label; last = child; continue; }
                        if (last == label) { after = child as Label; break; }
                        last = child;
                    }
                    if (before != null && after != null && before.text == stock.ToString() && after.text == total.ToString())
                    {
                        _stock = before;
                        _total = after;
                        return true;
                    }
                }
                if (_misses == 4 && _missLogs < 10) // the first miss after the one second wait: not just a window whose rows are being rebuilt
                {
                    _missLogs++;
                    UnityEngine.Debug.Log("[AttachedStorage] Panel row '" + one + "' not found in the entity panel.");
                }
                return false;
            }

            // The good's row: the nearest ancestor of the amount that also holds the good's name.
            private static VisualElement RowOf(VisualElement fragmentRoot, VisualElement amount)
            {
                for (var row = amount.parent; row != null && row != fragmentRoot.parent; row = row.parent)
                {
                    foreach (var label in row.Query<Label>().ToList())
                    {
                        if (IsName(label)) return row;
                    }
                }
                return amount.parent;
            }

            private static bool IsName(Label label) =>
                label.resolvedStyle.display != DisplayStyle.None && !string.IsNullOrEmpty(label.text)
                && !char.IsDigit(label.text[0]) && label.text != "/";
        }
    }
}
