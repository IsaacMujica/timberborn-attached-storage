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
using Timberborn.Persistence;
using Timberborn.StockpilePrioritySystem;
using Timberborn.Stockpiles;
using Timberborn.TemplateSystem;
using Timberborn.TickSystem;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Added to every storage (stock or modded Stockpile). When the storage touches a finished building on a side, the top
    /// or the bottom, it tops up that building's input inventories straight from its own stock, so the storage works as extra
    /// building storage. Only unreserved stock moves, and only into unreserved capacity, so hauler reservations stay valid.
    /// "Share" off: while attached, the storage is not a public output, so haulers fill it but cannot take its goods away.
    /// Fill through the building: while attached, each input good the storage can hold gets the storage's
    /// capacity added to the building's own inventory, so haulers and beavers deliver to the building itself; the storage stops
    /// taking deliveries of its own and only hands over what it already holds. Undone on detach, supply off or deletion.
    /// Several buildings share that capacity, see <see cref="SharedRoom"/>.
    /// Opt-in: a storage only attaches when the player ticks "Attach to touching building", or by itself
    /// when its entrance faces a building that takes one of its goods (it can't be reached any other way). The player's
    /// choice always wins over the automatic one.
    /// One good only, like the mod's own storages: the good picked in the storage, or the only one both can hold.
    /// Main thread only (Tick), like the game's inventory code.
    /// </summary>
    public sealed class AttachedSupply : TickableComponent, IAwakableComponent, IPersistentEntity, IPostLoadableEntity, IDeletableEntity, IUnconnectedBuildingBlocker, IAttachedPart
    {
        private static readonly ComponentKey SaveKey = new ComponentKey("AttachedSupply");
        // "Attach" replaces the 0.3 "Supply" key, which was on by default; old saves start from the new default.
        private static readonly PropertyKey<bool> AttachKey = new PropertyKey<bool>("Attach");
        private static readonly PropertyKey<bool> ShareKey = new PropertyKey<bool>("Share");
        private static readonly Vector3Int[] Sides =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
        };
        // The setter is private (set by the game's inventory initializer); null if a game update renames it, and then the
        // storage simply stays shared.
        private static readonly System.Reflection.MethodInfo SetPublicOutput =
            typeof(Inventory).GetProperty(nameof(Inventory.PublicOutput))?.GetSetMethod(true);
        private const System.Reflection.BindingFlags Private =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        private static readonly System.Reflection.MethodInfo SetPublicInput =
            typeof(Inventory).GetProperty(nameof(Inventory.PublicInput))?.GetSetMethod(true);
        private static readonly System.Reflection.MethodInfo SetCapacity =
            typeof(Inventory).GetProperty(nameof(Inventory.Capacity))?.GetSetMethod(true);
        private static readonly System.Reflection.FieldInfo AllowedGoodsField = typeof(Inventory).GetField("_allowedGoods", Private);
        private static readonly System.Reflection.FieldInfo StorableGoodsField =
            typeof(StorableGoodRegistry).GetField("_storableGoods", Private);
        private static bool CanExtend => SetCapacity != null && AllowedGoodsField != null && StorableGoodsField != null;
        private const int ScanEveryTicks = 25;
        private const int MoveEveryTicks = 5;

        private readonly List<Inventory> _targets = new List<Inventory>();
        private readonly HashSet<Vector3Int> _own = new HashSet<Vector3Int>();
        private readonly List<GoodAmount> _stock = new List<GoodAmount>();
        // building inventory -> (good, capacity added); what Shrink must give back
        private readonly Dictionary<Inventory, List<GoodAmount>> _extended = new Dictionary<Inventory, List<GoodAmount>>();
        private readonly List<Inventory> _gone = new List<Inventory>();
        private readonly List<Inventory> _hosts = new List<Inventory>(); // see LinkedHosts
        private readonly NeighbourWatch _watch;
        private readonly SharedRoom _room;
        private IBlockService _blockService;
        private AttachedSupplySettings _settings;
        private AttachedStorageRegistry _registry;
        private string _rowLabel;
        private Stockpile _stockpile;
        private SingleGoodAllower _allower;
        private Emptiable _emptiable;
        private GoodSupplier _supplier;
        private HostLink _link;
        private object _fillDriver;
        private int _drawnStock = -1;
        private bool _closed; // see AttachedStorage
        private string _extendedGood;
        private BlockObject _blockObject;
        private bool? _shareOverride;
        private bool? _attachOverride;
        private bool _entranceFaces;
        private bool _matching;
        private int _tick;
        private bool _leftToAttachedStorage;
        private int _lastLoggedCount;
        private bool _registered;
        private AttachedSupplyNeighbourhood _neighbourhood;
        private bool _dirty = true;
        private static int _stagger;
        private static int _moveLogs;

        public bool SupplyEnabled => _attachOverride ?? (_entranceFaces || _settings.AttachByDefault);
        /// <summary>"Empty goods to other warehouses" is on: no room for goods meanwhile, see <see cref="AttachedStorage.Emptying"/>.</summary>
        public bool Emptying => _emptiable != null && _emptiable.IsMarkedForEmptying;
        /// <summary>"Supply goods to other warehouses" is on, see <see cref="AttachedStorage.Supplying"/>.</summary>
        public bool Supplying => _supplier != null && _supplier.IsSupplying;
        public bool EntranceFaces => _entranceFaces;
        /// <summary>While attached, haulers reach it through its building, so it needs no path of its own while that building has one.</summary>
        public bool IsUnconnectedBlocked => _link != null && _link.Connected;
        public event System.EventHandler IsUnconnectedBlockedChanged;
        /// <summary>True when a touching building takes a good this storage can hold.</summary>
        public bool HasMatchingBuilding => _matching;
        public bool Share => _shareOverride ?? _settings.ShareByDefault;
        public int AttachedCount => _targets.Count;
        /// <summary>True while a touching building has this storage's room.</summary>
        public bool AddsRoom => !_closed && Attached;
        /// <summary>A touching building keeps this storage's goods; also true while it is emptied and gives no room.</summary>
        public bool Attached
        {
            get
            {
                foreach (var added in _extended.Values)
                {
                    if (added.Count > 0) return true;
                }
                return false;
            }
        }
        /// <summary>Attached beside a building that uses several goods it can hold, and none is picked, so it adds no room yet.</summary>
        public bool NeedsPick => SupplyEnabled && !Emptying && _matching && !AddsRoom && _allower != null && !_allower.HasAllowedGood;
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
                return Mathf.Min(shown, ExtraCapacity);
            }
        }
        public int ExtraCapacity => _stockpile?.Inventory?.Capacity ?? 0;
        public int MovedTotal { get; private set; }
        public bool LeftToAttachedStorage => _leftToAttachedStorage;
        public string RowLabel => _rowLabel ?? (_rowLabel = AttachedStorageRules.NameOf(_blockObject)
                                                              + " (" + AttachedStorageRules.Dimensions(_blockObject) + ")");

        public IReadOnlyList<GoodAmount> AddedTo(Inventory host) =>
            _extended.TryGetValue(host, out var added) ? added : (IReadOnlyList<GoodAmount>)System.Array.Empty<GoodAmount>();

        public AttachedSupply()
        {
            _watch = new NeighbourWatch(MarkDirty);
            _room = new SharedRoom(this, _extended, (target, amounts) => Change(target, amounts, 1, false));
        }

        public bool Shared => _room.Active;

        [Inject]
        public void InjectDependencies(IBlockService blockService, AttachedSupplySettings settings, AttachedStorageRegistry registry,
            AttachedSupplyNeighbourhood neighbourhood)
        {
            _neighbourhood = neighbourhood;
            _blockService = blockService;
            _settings = settings;
            _registry = registry;
        }

        public void Awake()
        {
            _stockpile = GetComponent<Stockpile>();
            _blockObject = GetComponent<BlockObject>();
            _allower = GetComponent<SingleGoodAllower>();
            if (_allower != null) _allower.DisallowedGoodsChanged += (sender, e) => MarkDirty(); // another good picked
            // The built-in attached storages are handled by AttachedStorage, not here.
            _tick = _stagger++ % ScanEveryTicks; // spread the scans over ticks
            _leftToAttachedStorage = AttachedStorageRules.IsAttachedStorage(_blockObject); // name list or AttachedStorageSpec
            if (_leftToAttachedStorage) DisableComponent(); // no ticks
            _link = new HostLink(GetComponent<HaulPrioritizable>(), () => IsUnconnectedBlockedChanged?.Invoke(this, System.EventArgs.Empty));
            _emptiable = GetComponent<Emptiable>();
            _supplier = GetComponent<GoodSupplier>();
            if (_leftToAttachedStorage || _emptiable == null) return;
            // An attached storage is awake, so this is enough; one that is asleep has no room to take back.
            _emptiable.MarkedForEmptying += (sender, e) => _dirty = true;
            _emptiable.UnmarkedForEmptying += (sender, e) => _dirty = true;
        }

        /// <summary>Something next to this storage was built, finished or removed: wake up and look again on the next tick.</summary>
        public void MarkDirty()
        {
            _dirty = true;
            if (!_leftToAttachedStorage && !Enabled) EnableComponent();
        }

        public void SetSupply(bool value)
        {
            _attachOverride = value;
            UpdateExtensions();
            ApplyShare();
            SyncHosts();
            MarkDirty(); // it may be asleep
        }

        public void SetShare(bool value)
        {
            _shareOverride = value;
            ApplyShare();
        }

        public override void Tick()
        {
            if (_leftToAttachedStorage) return;
            var inventory = _stockpile.Inventory;
            if (!_blockObject.IsFinished || inventory == null || !inventory.Enabled) return;
            _room.Tick(_registry, ExtraCapacity);
            if (!_registered)
            {
                _registered = true;
                _neighbourhood.Add(this);
            }
            var scan = _dirty || (!_settings.FastScan && _tick % ScanEveryTicks == 0);
            _tick++;
            if (scan)
            {
                _dirty = false;
                Rescan();
                UpdateExtensions();
                ApplyShare();
                SyncHosts();
                if (SupplyEnabled && _targets.Count != _lastLoggedCount)
                {
                    _lastLoggedCount = _targets.Count;
                    Debug.Log("[AttachedSupply] Storage at " + _blockObject.Coordinates + " touches " + _targets.Count
                        + " input inventories; entrance faces " + _entranceFaces + ", supply " + SupplyEnabled + ", share " + Share + ", public output "
                        + _stockpile.Inventory.PublicOutput);
                }
            }
            if (SupplyEnabled && _targets.Count > 0)
            {
                if (_tick % MoveEveryTicks != 0) return;
                SyncHosts();
                if (Emptying) return;
                Move(inventory);
                _room.PassOn(_registry);
            }
            else if (_settings.FastScan) DisableComponent(); // nothing to feed: no ticks until MarkDirty
        }

        /// <summary>Attaches as soon as a save is loaded, so the windows are right while paused; the first tick does the rest.</summary>
        public void PostLoadEntity() => AttachNow();

        private bool AttachNow()
        {
            var inventory = _stockpile?.Inventory;
            if (_leftToAttachedStorage || !_blockObject.IsFinished || inventory == null || !inventory.Enabled) return false;
            Rescan();
            UpdateExtensions();
            SyncHosts();
            return true;
        }

        // The buildings it works for now: those that got its room (also while it is emptied), or before a good is picked those
        // that take one of its goods. None while it is ordinary storage, which needs its own path and priority.
        private List<Inventory> LinkedHosts()
        {
            _hosts.Clear();
            if (!SupplyEnabled) return _hosts;
            foreach (var target in _targets)
            {
                if (_extendedGood == null ? Matches(target) : _extended.TryGetValue(target, out var added) && added.Count > 0) _hosts.Add(target);
            }
            return _hosts;
        }

        private void SyncHosts()
        {
            var hosts = LinkedHosts();
            _link.SyncPriority(hosts);
            _link.SyncConnection(hosts);
        }

        /// <summary>See <see cref="AttachedStorage.SyncWindow"/>.</summary>
        public void SyncWindow()
        {
            if (GoodToExtend() != _extendedGood || Emptying != _closed)
            {
                if (AttachNow()) ApplyShare(); // it may take deliveries itself again, or no longer
            }
            _link.SyncPriority(LinkedHosts());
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
            _room.BuildingChanged(_registry, ExtraCapacity, (Inventory)sender);
            DrawStock(false);
        }

        private void Rescan()
        {
            _targets.Clear();
            _own.Clear();
            _watch.Found.Clear();
            _matching = false;
            _entranceFaces = false;
            // The entrance block and its doorstep: whichever lies outside this storage is the tile it faces.
            var entrance = _blockObject.HasEntrance ? _blockObject.PositionedEntrance : null;
            foreach (var c in _blockObject.PositionedBlocks.GetOccupiedCoordinates()) _own.Add(c);
            foreach (var c in _own)
            {
                foreach (var side in Sides)
                {
                    var n = c + side;
                    if (_own.Contains(n)) continue;
                    var faced = entrance != null && (n == entrance.Coordinates || n == entrance.DoorstepCoordinates);
                    foreach (var other in _blockService.GetObjectsAt(n))
                    {
                        if (other == _blockObject || !other.IsFinished) continue;
                        if (other.GetComponent<Stockpile>() != null) continue; // storage never feeds storage
                        var inventories = other.GetComponent<Inventories>();
                        if (inventories == null) continue;
                        foreach (var any in inventories.AllInventories) _watch.Found.Add(any);
                        foreach (var inventory in inventories.EnabledInventories)
                        {
                            // A wide storage may touch the building with another block first, so the faced one always counts.
                            var known = _targets.Contains(inventory);
                            if (!inventory.IsInput || (known && !faced)) continue;
                            if (!known) _targets.Add(inventory);
                            if (!Matches(inventory)) continue;
                            _matching = true;
                            _entranceFaces |= faced;
                        }
                    }
                }
            }
            _watch.Update();
        }

        private void ApplyShare()
        {
            var inventory = _stockpile.Inventory;
            if (inventory == null || !inventory.Enabled || SetPublicOutput == null) return;
            // Beside a building that doesn't use its good, it stays normal storage.
            var publicOutput = !(SupplyEnabled && _targets.Count > 0 && !Share && (AddsRoom || !CanExtend));
            // While the building holds the extra capacity, deliveries go to the building, not to this storage.
            var publicInput = !AddsRoom || SetPublicInput == null;
            if (inventory.PublicOutput == publicOutput && inventory.PublicInput == publicInput) return;
            // The district registry reads PublicOutput/PublicInput when the inventory is (un)registered, so re-register around the change.
            inventory.Disable();
            SetPublicOutput.Invoke(inventory, new object[] { publicOutput });
            SetPublicInput?.Invoke(inventory, new object[] { publicInput });
            inventory.Enable();
        }

        // The picked good, or the only good that both the storage and the touching buildings can hold; else null.
        private string GoodToExtend()
        {
            if (_allower != null && _allower.HasAllowedGood) return _allower.AllowedGood;
            string only = null;
            foreach (var target in _targets)
            {
                foreach (var allowed in target.AllowedGoods)
                {
                    var good = allowed.StorableGood.GoodId;
                    if (good == only || !target.Takes(good) || !Holds(_stockpile.Inventory, good)) continue;
                    if (only != null) return null;
                    only = good;
                }
            }
            return only;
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
            var picked = GoodToExtend();
            // Shown as picked too, like in the mod's own storages.
            if (picked != null && SupplyEnabled && _allower != null && !_allower.HasAllowedGood) _allower.Allow(picked);
            var changed = picked != _extendedGood;
            _extendedGood = picked;
            _gone.Clear();
            foreach (var target in _extended.Keys)
            {
                if (changed || !SupplyEnabled || !_targets.Contains(target)) _gone.Add(target);
            }
            foreach (var target in _gone) Shrink(target);
            if (SupplyEnabled && CanExtend)
            {
                foreach (var target in _targets)
                {
                    if (!_extended.ContainsKey(target)) Extend(target);
                }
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
                if (good != _extendedGood || !target.Takes(good) || !Holds(storage, good)) continue;
                added.Add(new GoodAmount(good, storage.Capacity));
                break; // a good that one recipe takes and another makes is listed twice; it gets the room once
            }
            _extended[target] = added; // remembered even when empty, so the building is not rescanned every time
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
            _room.Settle(_registry, ExtraCapacity, switched);
            Debug.Log("[AttachedSupply] Storage at " + _blockObject.Coordinates + " adds " + storage.Capacity + " capacity for "
                + _extendedGood + " to " + target.ComponentName + " at " + target.GetComponent<BlockObject>()?.Coordinates);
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
            if (!_closed) _room.Settle(_registry, ExtraCapacity, switched);
        }

        private bool Matches(Inventory target)
        {
            foreach (var allowed in target.AllowedGoods)
            {
                var good = allowed.StorableGood.GoodId;
                if (target.Takes(good) && Holds(_stockpile.Inventory, good)) return true;
            }
            return false;
        }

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

        public void DeleteEntity()
        {
            _neighbourhood.Remove(this);
            _watch.Clear();
            _link.StopWatching();
            _gone.Clear();
            _gone.AddRange(_extended.Keys);
            foreach (var target in _gone) Shrink(target);
        }

        private void Move(Inventory source)
        {
            _stock.Clear();
            _stock.AddRange(source.Stock);
            foreach (var good in _stock)
            {
                var available = source.UnreservedAmountInStock(good.GoodId);
                foreach (var target in _targets)
                {
                    if (available <= 0) break;
                    if (!target.Enabled || !target.Takes(good.GoodId)) continue;
                    var amount = Mathf.Min(available, target.UnreservedCapacity(good.GoodId));
                    if (amount <= 0) continue;
                    var moved = new GoodAmount(good.GoodId, amount);
                    source.TakeExisting(moved);
                    target.GiveExisting(moved);
                    available -= amount;
                    MovedTotal += amount;
                    if (_moveLogs < 50)
                    {
                        _moveLogs++;
                        Debug.Log("[AttachedSupply] Moved " + amount + " " + good.GoodId + " from storage at "
                            + _blockObject.Coordinates + " to " + target.ComponentName + " at "
                            + target.GetComponent<BlockObject>()?.Coordinates);
                    }
                }
            }
        }

        public void Save(IEntitySaver entitySaver)
        {
            var saver = entitySaver.GetComponent(SaveKey);
            if (_attachOverride.HasValue) saver.Set(AttachKey, _attachOverride.Value);
            if (_shareOverride.HasValue) saver.Set(ShareKey, _shareOverride.Value);
        }

        public void Load(IEntityLoader entityLoader)
        {
            if (!entityLoader.TryGetComponent(SaveKey, out var loader)) return;
            if (loader.Has(AttachKey)) _attachOverride = loader.Get(AttachKey);
            if (loader.Has(ShareKey)) _shareOverride = loader.Get(ShareKey);
        }
    }
}
