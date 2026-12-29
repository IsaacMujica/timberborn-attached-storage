using System;
using System.Collections.Generic;
using Timberborn.Goods;
using Timberborn.InventorySystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// One storage attached to several buildings: its room is shared, never given in full to each. A
    /// building gets what the others don't use. Goods on their way count as used, so two haulers can't book the same place.
    /// A building's room never drops below what it uses, so sharing makes no stock unwanted, also in a save from before 0.4.8
    /// where the buildings together hold more than the storage: that is used up first.
    /// Taking room away happens at once, inside the inventory event. Giving it back waits for the storage's next tick: a
    /// hauler that delivers first frees its booked place and then gives the goods, and nobody may take the place in between.
    /// </summary>
    internal sealed class SharedRoom
    {
        private readonly IAttachedPart _part;
        private readonly Dictionary<Inventory, List<GoodAmount>> _rooms; // the storage's own list: building, room it has per good
        private readonly Action<Inventory, List<GoodAmount>> _change;
        private bool _changed; // since the last tick
        // Losing unused room changes no building's use, so the event it raises is no reason to take room from the building that
        // is in the middle of a delivery.
        private static bool _taking;

        /// <summary>More than one building has this storage's room.</summary>
        public bool Active { get; private set; }

        public SharedRoom(IAttachedPart part, Dictionary<Inventory, List<GoodAmount>> rooms, Action<Inventory, List<GoodAmount>> change)
        {
            _part = part;
            _rooms = rooms;
            _change = change;
        }

        /// <summary>A building was added or removed. Call before its limits change, and <see cref="Settle"/> after.</summary>
        public bool CountBuildings()
        {
            var buildings = 0;
            foreach (var room in _rooms.Values)
            {
                if (room.Count > 0) buildings++;
            }
            var was = Active;
            Active = buildings > 1;
            return was != Active;
        }

        /// <summary>Gives every building its share again. switched: sharing began or ended, so other storages count their part again.</summary>
        public void Settle(AttachedStorageRegistry registry, int capacity, bool switched)
        {
            if (switched)
            {
                foreach (var pair in _rooms)
                {
                    if (pair.Key != null && pair.Value.Count > 0) AttachedRoom.LimitChanged(pair.Key, new List<GoodAmount>(pair.Value));
                }
            }
            Fit(registry, capacity, null, true);
        }

        /// <summary>Stock or bookings of one building changed: the others lose at once what it uses now.</summary>
        public void BuildingChanged(AttachedStorageRegistry registry, int capacity, Inventory building)
        {
            if (!Active) return;
            _changed = true;
            if (!_taking) Fit(registry, capacity, building, false);
        }

        /// <summary>
        /// Every tick: gives back room that became free. The building that changed is counted here too: in a save from before
        /// 0.4.8 it may have more room than its share, and that ends as its goods are used.
        /// </summary>
        public void Tick(AttachedStorageRegistry registry, int capacity)
        {
            if (!_changed) return;
            _changed = false;
            if (Active) Fit(registry, capacity, null, true);
        }

        // More room raises the building's inventory event, which may come back here for the same storage. That ends: a second
        // look only takes room.
        private void Fit(AttachedStorageRegistry registry, int capacity, Inventory except, bool grow)
        {
            foreach (var pair in _rooms)
            {
                var building = pair.Key;
                if (building == null || building == except) continue;
                var rooms = pair.Value;
                for (var i = 0; i < rooms.Count; i++)
                {
                    var good = rooms[i].GoodId;
                    var room = capacity;
                    foreach (var other in _rooms)
                    {
                        if (other.Key != building && other.Key != null && other.Value.Count > 0) room -= registry.Used(other.Key, _part, good);
                    }
                    room = Math.Max(room, registry.Used(building, _part, good));
                    var change = room - rooms[i].Amount;
                    if (change == 0 || (change > 0 && !grow)) continue;
                    rooms[i] = new GoodAmount(good, room);
                    var before = _taking;
                    _taking = change < 0;
                    try
                    {
                        _change(building, new List<GoodAmount> { new GoodAmount(good, change) });
                    }
                    finally
                    {
                        _taking = before;
                    }
                }
            }
        }

        /// <summary>
        /// The goods in a shared storage are there for each building it touches: one that lacks some for its own room gets
        /// them from another's part of the storage. Without this the first building filled would keep the whole storage.
        /// </summary>
        public void PassOn(AttachedStorageRegistry registry)
        {
            if (!Active) return;
            foreach (var to in _rooms)
            {
                if (to.Key == null || !to.Key.Enabled) continue;
                for (var i = 0; i < to.Value.Count; i++)
                {
                    var good = to.Value[i].GoodId;
                    foreach (var from in _rooms)
                    {
                        if (from.Key == to.Key || from.Key == null || !from.Key.Enabled || from.Value.Count == 0) continue;
                        var lacks = Math.Min(registry.OwnRoomFree(to.Key, good), to.Key.UnreservedCapacity(good));
                        var amount = Math.Min(lacks, Math.Min(registry.Held(from.Key, _part, good), from.Key.UnreservedAmountInStock(good)));
                        if (amount <= 0) continue;
                        var moved = new GoodAmount(good, amount);
                        from.Key.TakeExisting(moved);
                        to.Key.GiveExisting(moved);
                    }
                }
            }
        }
    }
}
