using System.Collections.Generic;
using Bindito.Core;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.BuildingsReachability;
using Timberborn.Emptying;
using Timberborn.EntitySystem;
using Timberborn.Goods;
using Timberborn.Hauling;
using Timberborn.InventorySystem;
using Timberborn.Localization;
using Timberborn.StockpilePrioritySystem;
using Timberborn.Stockpiles;
using Timberborn.TemplateSystem;
using Timberborn.Persistence;
using Timberborn.TickSystem;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Added to every attached-storage building (see <see cref="AttachedStorageRules"/>). It is not city storage: while it
    /// touches a finished building, that building's input inventory gets the storage's capacity for every good both can hold,
    /// so haulers deliver through the building's own entrance. Several buildings share it, see <see cref="SharedRoom"/>.
    /// The storage itself takes no deliveries and offers nothing to haulers. Undone when the building goes away or the storage is deleted. Main thread only (Tick).
    /// </summary>
    public sealed class AttachedStorage : TickableComponent, IAwakableComponent, IDeletableEntity, IUnconnectedBuildingBlocker, IAttachedPart, IPersistentEntity, IPostLoadableEntity
    {
        private const System.Reflection.BindingFlags Private =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        // Private setters and fields of the game's inventory code; null after a game update renames them, and then the
        // storage does nothing (logged once) instead of corrupting the inventory.
        private static readonly System.Reflection.MethodInfo SetPublicInput =
            typeof(Inventory).GetProperty(nameof(Inventory.PublicInput))?.GetSetMethod(true);
        private static readonly System.Reflection.MethodInfo SetPublicOutput =
            typeof(Inventory).GetProperty(nameof(Inventory.PublicOutput))?.GetSetMethod(true);
        private static readonly System.Reflection.MethodInfo SetCapacity =
            typeof(Inventory).GetProperty(nameof(Inventory.Capacity))?.GetSetMethod(true);
        private static readonly System.Reflection.FieldInfo AllowedGoodsField = typeof(Inventory).GetField("_allowedGoods", Private);
        private static readonly System.Reflection.FieldInfo StorableGoodsField =
            typeof(StorableGoodRegistry).GetField("_storableGoods", Private);
        private static bool CanExtend => SetCapacity != null && AllowedGoodsField != null && StorableGoodsField != null
                                         && SetPublicInput != null && SetPublicOutput != null;
        private static bool _loggedCannotExtend;
        private const int ScanEveryTicks = 25;
        // Fast scan: every this many checks the neighbours are searched anyway, for changes no event reports.
        private const int SearchEveryChecks = 10;
        private static readonly ComponentKey SaveKey = new ComponentKey("AttachedStorage");
        private static readonly PropertyKey<bool> OutputKey = new PropertyKey<bool>("Output");
        private bool _output;

        private readonly List<Inventory> _targets = new List<Inventory>();
        private readonly Dictionary<Inventory, List<GoodAmount>> _extended = new Dictionary<Inventory, List<GoodAmount>>();
        private readonly List<Inventory> _gone = new List<Inventory>();
        private readonly SharedRoom _room;
        private IBlockService _blockService;
        private AttachedStorageRegistry _registry;
        private AttachedSupplySettings _settings;
        private Stockpile _stockpile;
        private SingleGoodAllower _allower;
        private HostLink _link;
        private object _fillDriver;
        private int _drawnStock = -1;
        private Emptiable _emptiable;
        private GoodSupplier _supplier;
        private bool _closed; // what is in _extended was attached while emptying: capacity only, no room for goods
        private string _extendedGood;
        private readonly List<string> _shared = new List<string>();
        private readonly List<string> _planned = new List<string>();
        /// <summary>
        /// Goods its building takes that this storage can hold; empty when the building uses none of them, null when it touches
        /// no building (or is not attached storage), so there is nothing to choose by. Until it is attached, for example while
        /// either of the two is a construction site, they come from the buildings it touches now.
        /// </summary>
        public IReadOnlyList<string> SelectableGoods
        {
            get
            {
                if (!IsAttachedType) return null;
                if (_shared.Count > 0) return _shared;
                return AttachedStorageRules.PlannedGoods(_blockService, _blockObject, _output, _planned) ? _planned : null;
            }
        }

        /// <summary>Text key that says why it adds no room to any building yet, or null once a building shares its goods.</summary>
        public string WaitingNote
        {
            get
            {
                if (_shared.Count > 0) return null;
                if (!AttachedStorageRules.PlannedGoods(_blockService, _blockObject, _output, _planned)) return "AttachedStorage.NoteUnbuilt";
                if (_planned.Count > 0) return "AttachedStorage.NoteWaiting";
                if (!CanOutput) return "AttachedStorage.NoteNoMatch";
                AttachedStorageRules.PlannedGoods(_blockService, _blockObject, !_output, _planned);
                return _planned.Count > 0 ? "AttachedStorage.NoteSwitch" : "AttachedStorage.NoteNoMatch";
            }
        }
        private BlockObject _blockObject;
        private int _tick;
        private bool _scanned;
        private int _checks;
        private bool _dirty = true;
        private bool _touchesWrongSide;
        private readonly NeighbourWatch _watch;
        private static int _stagger;
        private bool _reported;

        /// <summary>Haulers and builders reach it through its building's entrance, so it counts as connected while that building is.</summary>
        public bool IsUnconnectedBlocked => _link != null && _link.Connected;
        public event System.EventHandler IsUnconnectedBlockedChanged;

        public BlockObject BlockObject => _blockObject;

        /// <summary>Footprint as "XxYxZ" (e.g. "1x1x2"), from the blocks it occupies.</summary>
        public string Dimensions
        {
            get
            {
                return _dimensions ?? (_dimensions = AttachedStorageRules.Dimensions(_blockObject));
            }
        }

        private string _dimensions;
        private string _rowLabel;
        private ILoc _loc;
        public int Capacity => _stockpile?.Inventory?.Capacity ?? 0;
        public string DisplayName { get; private set; }
        public string RowLabel => _rowLabel ?? (_rowLabel = (AttachedStorageRules.ShortName(DisplayName) != null
            ? _loc.T(AttachedStorageRules.ShortKey(DisplayName)) : AttachedStorageRules.NameOf(_blockObject)) + " (" + Dimensions + ")");
        // Decorates every stockpile; only the attached-storage templates do anything.
        public bool IsAttachedType => DisplayName != null;

        /// <summary>Output mode: holds the building's products instead of adding room for what it takes.</summary>
        public bool Output => _output;
        public bool CanOutput { get; private set; }

        /// <summary>The good it adds room for, or null.</summary>
        public string PickedGood => _extendedGood;

        /// <summary>Its building has several goods it could hold and none is picked, so it adds no room yet.</summary>
        public bool NeedsPick => _allower != null && !_allower.HasAllowedGood && _shared.Count > 1;

        /// <summary>It adds room for its picked good, but no building it touches uses or makes that good now.</summary>
        public bool Idle
        {
            get
            {
                if (_extendedGood == null || !AttachedToAny()) return false;
                foreach (var host in _extended.Keys)
                {
                    if (host && host.LimitedAmount(_extendedGood) > 0) return false;
                }
                return true;
            }
        }

        /// <summary>What it holds for its own window: its share of the buildings' stock, plus goods still in the storage itself.</summary>
        public int ShownStock
        {
            get
            {
                var shown = _stockpile.Inventory.TotalAmountInStock;
                foreach (var pair in _extended)
                {
                    if (!pair.Key) continue;
                    foreach (var added in pair.Value)
                    {
                        shown += _closed ? AttachedStorageRegistry.HeldEmptied(pair.Key, added) : _registry.Held(pair.Key, this, added.GoodId);
                    }
                }
                return Mathf.Min(shown, Capacity);
            }
        }

        /// <summary>
        /// "Empty goods to other warehouses" is on. Its goods are in the building, where the game's button doesn't reach them, so
        /// it gives no good any room meanwhile: what is above the building's own limit is then unwanted stock, which haulers
        /// carry away. The building keeps the total capacity, or those goods would block everything else it takes and makes.
        /// </summary>
        public bool Emptying => _emptiable != null && _emptiable.IsMarkedForEmptying;

        /// <summary>"Supply goods to other warehouses" is on. It finds only the storage's own, empty inventory, so the window says so.</summary>
        public bool Supplying => _supplier != null && _supplier.IsSupplying;

        /// <summary>Attached to nothing because its flat back is against no building, only another side.</summary>
        public bool WrongSide { get; private set; }

        /// <summary>Switches mode: room is taken back from the building now and given again at once for the new mode.</summary>
        public void SetOutput(bool output)
        {
            output &= CanOutput;
            if (output == _output) return;
            _output = output;
            _dirty = true;
            _gone.Clear();
            _gone.AddRange(_extended.Keys);
            foreach (var target in _gone) Shrink(target);
            _tick = 0;
            AttachNow();
        }

        public AttachedStorage()
        {
            _watch = new NeighbourWatch(MarkDirty);
            _room = new SharedRoom(this, _extended, (target, amounts) => Change(target, amounts, 1, false));
        }

        public bool Shared => _room.Active;

        /// <summary>Something next to this storage was built, finished, removed or switched: search again on the next check.</summary>
        public void MarkDirty() => _dirty = true;

        [Inject]
        public void InjectDependencies(IBlockService blockService, AttachedStorageRegistry registry, AttachedSupplySettings settings, ILoc loc)
        {
            _loc = loc;
            _settings = settings;
            _blockService = blockService;
            _registry = registry;
        }

        public void Awake()
        {
            _stockpile = GetComponent<Stockpile>();
            _allower = GetComponent<SingleGoodAllower>();
            _link = new HostLink(GetComponent<HaulPrioritizable>(), () => IsUnconnectedBlockedChanged?.Invoke(this, System.EventArgs.Empty));
            _blockObject = GetComponent<BlockObject>();
            _emptiable = GetComponent<Emptiable>();
            _supplier = GetComponent<GoodSupplier>();
            if (_settings.StaggerScan) _tick = _stagger++ % ScanEveryTicks; // spread the scans of all storages over ticks
            var template = GetComponent<TemplateSpec>()?.TemplateName;
            DisplayName = AttachedStorageRules.ShortName(template)
                          ?? (GetComponent<AttachedStorageSpec>() != null ? AttachedStorageRules.PlainLabel(template) : null);
            CanOutput = DisplayName != null && AttachedStorageRules.CanOutput(_blockObject);
            _output &= CanOutput;
            if (!IsAttachedType) DisableComponent(); // no ticks on ordinary storage
            if (!IsAttachedType || _emptiable == null) return;
            _emptiable.MarkedForEmptying += CheckNextTick;
            _emptiable.UnmarkedForEmptying += CheckNextTick;
        }

        private void CheckNextTick(object sender, System.EventArgs e)
        {
            _dirty = true;
            _tick = 0;
        }

        /// <summary>Goods and amounts this storage adds to the given building inventory (empty if none).</summary>
        public IReadOnlyList<GoodAmount> AddedTo(Inventory host) =>
            _extended.TryGetValue(host, out var added) ? added : (IReadOnlyList<GoodAmount>)System.Array.Empty<GoodAmount>();

        public override void Tick()
        {
            if (!IsAttachedType) return;
            var inventory = _stockpile?.Inventory;
            if (!_blockObject.IsFinished || inventory == null || !inventory.Enabled) return;
            _room.Tick(_registry, Capacity);
            // The first scan comes at once (after a load or when just built); later ones are spread over ticks.
            if (_tick++ % ScanEveryTicks != 0 && _scanned) return;
            _scanned = true;
            var search = _dirty || !_settings.FastScan || _checks % SearchEveryChecks == 0;
            _checks++;
            _dirty = false;
            if (!Attach(inventory, search)) return;
            SyncPriority();
            _link.SyncConnection(_targets);
            CloseOwnInventory(inventory);
            if (!_reported)
            {
                _reported = true;
                ReportIfUnattached();
            }
            if (Emptying) return; // haulers empty the storage itself too
            HandOverStock(inventory);
            if (!_output) _room.PassOn(_registry);
        }

        /// <summary>
        /// Attaches as soon as a save is loaded, so the windows are right while the game is still paused. Every building is
        /// already finished and its inventories enabled here. No goods move until the first tick.
        /// </summary>
        public void PostLoadEntity() => AttachNow();

        // Stays marked, so the next tick does the rest.
        private void AttachNow()
        {
            var inventory = _stockpile?.Inventory;
            if (!IsAttachedType || !_blockObject.IsFinished || inventory == null || !inventory.Enabled || !Attach(inventory, true)) return;
            SyncPriority();
            _link.SyncConnection(_targets);
        }

        // Finds the buildings it touches (search, else the ones found last) and gives them its room; false when a game update
        // makes that impossible.
        private bool Attach(Inventory inventory, bool search)
        {
            if (!CanExtend)
            {
                if (!_loggedCannotExtend) Debug.LogError("[AttachedStorage] Game inventory internals changed; attached storage disabled.");
                _loggedCannotExtend = true;
                return false;
            }
            if (search)
            {
                AttachedStorageRules.TouchingInputs(_blockService, _blockObject, _targets, _output, _watch.Found);
                _watch.Update();
                _touchesWrongSide = AttachedStorageRules.TouchesWithWrongSide(_blockService, _blockObject);
            }
            SyncSelection(inventory);
            UpdateExtensions();
            WrongSide = _touchesWrongSide && !AttachedToAny();
            return true;
        }

        private bool AttachedToAny()
        {
            foreach (var added in _extended.Values)
            {
                if (added.Count > 0) return true;
            }
            return false;
        }

        // Once, on its first scan: a storage that attaches to nothing says why, so a wrong setup shows in the log.
        private void ReportIfUnattached()
        {
            foreach (var added in _extended.Values)
            {
                if (added.Count > 0) return;
            }
            Debug.Log("[AttachedStorage] " + DisplayName + " at " + _blockObject.Coordinates + " attaches to nothing: "
                + (_output ? "output" : "input") + " mode, " + _targets.Count + " touching inventories, goods ["
                + string.Join(", ", _shared) + "], picked " + (_extendedGood ?? "none"));
        }

        // Goods already in the storage (older saves, or Attached Supply before this mod) go into the building.
        private void HandOverStock(Inventory source)
        {
            if (source.Stock.Count == 0) return;
            var stock = new List<GoodAmount>(source.Stock);
            foreach (var good in stock)
            {
                var available = source.UnreservedAmountInStock(good.GoodId);
                foreach (var target in _targets)
                {
                    if (available <= 0) break;
                    if (!target.Enabled || !Uses(target, good.GoodId)) continue;
                    var amount = Mathf.Min(available, target.UnreservedCapacity(good.GoodId));
                    if (amount <= 0) continue;
                    var moved = new GoodAmount(good.GoodId, amount);
                    source.TakeExisting(moved);
                    target.GiveExisting(moved);
                    available -= amount;
                }
            }
        }

        // The storage is only extra room for the building: no deliveries to it and nothing taken from it by haulers.
        private static void CloseOwnInventory(Inventory inventory)
        {
            if (!inventory.PublicInput && !inventory.PublicOutput) return;
            // The district registry reads PublicInput/PublicOutput when the inventory is (un)registered, so re-register around it.
            inventory.Disable();
            SetPublicInput.Invoke(inventory, new object[] { false });
            SetPublicOutput.Invoke(inventory, new object[] { false });
            inventory.Enable();
        }

        // The storage holds only what its building takes: one such good is picked by itself, any other pick is undone.
        private void SyncSelection(Inventory storage)
        {
            _shared.Clear();
            foreach (var target in _targets)
            {
                foreach (var allowed in target.AllowedGoods)
                {
                    var good = allowed.StorableGood.GoodId;
                    if (Uses(target, good) && Holds(storage, good) && !_shared.Contains(good)) _shared.Add(good);
                }
            }
            if (_allower != null && _shared.Count > 0)
            {
                if (_allower.HasAllowedGood && !_shared.Contains(_allower.AllowedGood))
                {
                    if (_shared.Count == 1) _allower.Allow(_shared[0]);
                    else _allower.Disallow();
                }
                else if (!_allower.HasAllowedGood && _shared.Count == 1)
                {
                    _allower.Allow(_shared[0]);
                }
            }
            var selected = _allower != null && _allower.HasAllowedGood ? _allower.AllowedGood : null;
            if (selected == _extendedGood) return;
            // A new pick: take the old good's room back from every building, then extend again for the new one.
            _gone.Clear();
            _gone.AddRange(_extended.Keys);
            foreach (var target in _gone) Shrink(target);
            _extendedGood = selected;
        }

        /// <summary>"Prioritized by haulers" on the storage and on its building stay the same, see <see cref="HostLink"/>.</summary>
        public void SyncPriority() => _link.SyncPriority(_targets);

        /// <summary>
        /// Called by its window on every frame, so another picked good, "Empty goods" and "Prioritized by haulers" count at once,
        /// also while the game is paused.
        /// </summary>
        public void SyncWindow()
        {
            var picked = _allower != null && _allower.HasAllowedGood ? _allower.AllowedGood : null;
            if (picked != _extendedGood || Emptying != _closed) AttachNow();
            SyncPriority();
        }

        /// <summary>
        /// Draws what it holds in the storage itself, see <see cref="FillLook"/>. Always right after the game drew the storage's
        /// own stock, else only when the number changed.
        /// </summary>
        internal void DrawStock(bool always)
        {
            if (_stockpile?.Inventory == null) return;
            var shown = ShownStock;
            if (!always && shown == _drawnStock) return;
            _drawnStock = shown;
            FillLook.Draw(_fillDriver ?? (_fillDriver = FillLook.DriverOf(this)), shown);
        }

        private void OnHostStockChanged(object sender, InventoryChangedEventArgs e)
        {
            _room.BuildingChanged(_registry, Capacity, (Inventory)sender);
            DrawStock(false);
        }

        private void UpdateExtensions()
        {
            // Emptying was switched: give everything back, then attach again with or without room for goods.
            if (Emptying != _closed)
            {
                _gone.Clear();
                _gone.AddRange(_extended.Keys);
                foreach (var target in _gone) Shrink(target);
                _closed = Emptying;
            }
            _gone.Clear();
            foreach (var target in _extended.Keys)
            {
                if (!_targets.Contains(target)) _gone.Add(target);
            }
            foreach (var target in _gone) Shrink(target);
            foreach (var target in _targets)
            {
                if (!_extended.ContainsKey(target)) Extend(target);
            }
            DrawStock(false);
        }

        private void Extend(Inventory target)
        {
            var storage = _stockpile.Inventory;
            var added = new List<GoodAmount>();
            foreach (var allowed in target.AllowedGoods)
            {
                var good = allowed.StorableGood.GoodId;
                if (_allower != null && good != _extendedGood) continue; // only the storage's picked good
                // A good that one recipe takes and another makes is listed twice; it still gets the room once.
                if (Uses(target, good) && Holds(storage, good) && !added.Exists(a => a.GoodId == good)) added.Add(new GoodAmount(good, storage.Capacity));
            }
            var max = AttachedStorageRules.MaxAttachments(target.GetComponent<BlockObject>());
            if (added.Count > 0 && max > 0 && _registry.For(target).Count >= max) return; // full: try again next scan
            _extended[target] = added; // remembered even when empty, so the building is not rechecked every scan
            if (added.Count == 0) return;
            if (_closed)
            {
                target.InventoryChanged += OnHostStockChanged; // draws it getting emptier; Shrink undoes it
                Change(target, added, 1, true);
                return;
            }
            // Listed first: the change raises the building's inventory event, and then every storage must be counted.
            var switched = _room.CountBuildings();
            _registry.Add(target, this);
            target.InventoryChanged += OnHostStockChanged;
            Change(target, added, 1, false);
            _room.Settle(_registry, Capacity, switched);
            Debug.Log("[AttachedStorage] " + DisplayName + " at " + _blockObject.Coordinates + " adds " + storage.Capacity
                + " capacity for " + string.Join(", ", added.ConvertAll(a => a.GoodId)) + (_output ? " (output)" : "") + " to " + target.ComponentName + " at "
                + target.GetComponent<BlockObject>()?.Coordinates + "; capacity now " + target.Capacity
                + "; free room " + string.Join(", ", added.ConvertAll(a => a.GoodId + " " + target.UnreservedCapacity(a.GoodId))));
        }

        private void Shrink(Inventory target)
        {
            var added = _extended[target];
            _extended.Remove(target);
            _registry.Remove(target, this);
            if (added.Count == 0) return;
            var switched = !_closed && _room.CountBuildings();
            if (target != null)
            {
                target.InventoryChanged -= OnHostStockChanged;
                Change(target, added, -1, _closed);
            }
            if (!_closed) _room.Settle(_registry, Capacity, switched);
            if (target == null) return;
            Debug.Log("[AttachedStorage] " + DisplayName + " at " + _blockObject.Coordinates + " removed from "
                + target.ComponentName + "; capacity now " + target.Capacity);
        }

        // Input mode: goods the building takes; output mode: goods it makes.
        private bool Uses(Inventory target, string good) => _output ? target.Gives(good) : target.Takes(good);

        private static bool Holds(Inventory storage, string good)
        {
            foreach (var allowed in storage.AllowedGoods)
            {
                if (allowed.StorableGood.GoodId == good) return true;
            }
            return false;
        }

        // Adds (sign 1) or removes (sign -1) the amounts from the building's per-good limits and its total capacity.
        // An emptied storage (closed) changes the capacity only.
        private static void Change(Inventory target, List<GoodAmount> amounts, int sign, bool closed)
        {
            var registry = AllowedGoodsField.GetValue(target);
            var list = (System.Collections.IList)StorableGoodsField.GetValue(registry);
            var total = 0;
            foreach (var amount in amounts)
            {
                if (closed) total += amount.Amount;
                for (var i = 0; i < list.Count && !closed; i++)
                {
                    var entry = (StorableGoodAmount)list[i];
                    if (entry.StorableGood.GoodId != amount.GoodId) continue;
                    list[i] = new StorableGoodAmount(entry.StorableGood, Mathf.Max(0, entry.Amount + sign * amount.Amount));
                    AttachedRoom.Change(target, amount.GoodId, sign * amount.Amount); // also above the recipe amount
                    total += amount.Amount;
                    break;
                }
            }
            SetCapacity.Invoke(target, new object[] { Mathf.Max(0, target.Capacity + sign * total) });
            if (!closed) AttachedRoom.LimitChanged(target, amounts);
        }

        public void Save(IEntitySaver entitySaver)
        {
            if (_output) entitySaver.GetComponent(SaveKey).Set(OutputKey, true);
        }

        // Missing data loads as Input, so older saves keep the old behaviour.
        public void Load(IEntityLoader entityLoader)
        {
            if (entityLoader.TryGetComponent(SaveKey, out var loader) && loader.Has(OutputKey)) _output = loader.Get(OutputKey);
        }

        public void DeleteEntity()
        {
            _watch.Clear();
            _link.StopWatching();
            _gone.Clear();
            _gone.AddRange(_extended.Keys);
            foreach (var target in _gone) Shrink(target);
        }
    }
}
