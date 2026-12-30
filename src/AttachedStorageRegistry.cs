using System.Collections.Generic;
using Timberborn.Goods;
using Timberborn.InventorySystem;
using Timberborn.SingletonSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>A storage that adds room to a building: one row in that building's window.</summary>
    public interface IAttachedPart
    {
        string RowLabel { get; }
        /// <summary>Its room is shared between several buildings.</summary>
        bool Shared { get; }
        IReadOnlyList<GoodAmount> AddedTo(Inventory host);
    }

    /// <summary>Per game: which attached storages currently add capacity to each building inventory (for the building window).</summary>
    public sealed class AttachedStorageRegistry : IUnloadableSingleton
    {
        private static readonly List<IAttachedPart> None = new List<IAttachedPart>();
        private readonly Dictionary<Inventory, List<IAttachedPart>> _byHost = new Dictionary<Inventory, List<IAttachedPart>>();

        public void Unload()
        {
            AttachedRoom.Clear();
            BatteryPower.Clear();
        }

        public void Add(Inventory host, IAttachedPart storage)
        {
            if (!_byHost.TryGetValue(host, out var list)) _byHost[host] = list = new List<IAttachedPart>();
            if (!list.Contains(storage)) list.Add(storage);
        }

        public void Remove(Inventory host, IAttachedPart storage)
        {
            if (!_byHost.TryGetValue(host, out var list)) return;
            list.Remove(storage);
            if (list.Count == 0) _byHost.Remove(host);
        }

        public IReadOnlyList<IAttachedPart> For(Inventory host) => _byHost.TryGetValue(host, out var list) ? list : None;

        public static int AmountAdded(IAttachedPart storage, Inventory host, string good)
        {
            foreach (var added in storage.AddedTo(host))
            {
                if (added.GoodId == good) return added.Amount;
            }
            return 0;
        }

        /// <summary>True when the storage takes part in this good, also when other buildings use all of its shared room now.</summary>
        public static bool Adds(IAttachedPart storage, Inventory host, string good)
        {
            foreach (var added in storage.AddedTo(host))
            {
                if (added.GoodId == good) return true;
            }
            return false;
        }

        /// <summary>How much of the building's stock of a good is in this storage.</summary>
        public int Held(Inventory host, IAttachedPart storage, string good) => Part(host, storage, good, host.AmountInStock(good));

        /// <summary>
        /// What is still in a storage that is being emptied: the building's stock above its limit, which no longer counts this
        /// storage's room.
        /// shortcut: two storages of one building emptied for the same good both show that stock; divide it if a player asks.
        /// </summary>
        public static int HeldEmptied(Inventory host, GoodAmount room) =>
            AttachedRoomMath.Held(host.AmountInStock(room.GoodId), host.LimitedAmount(room.GoodId), 0, 0, room.Amount);

        /// <summary>Like <see cref="Held"/>, with the goods that haulers are bringing.</summary>
        public int Used(Inventory host, IAttachedPart storage, string good) =>
            Part(host, storage, good, host.AmountInStock(good) + host.ReservedCapacity(good));

        /// <summary>What still fits in the building's own room for a good, without any storage.</summary>
        public int OwnRoomFree(Inventory host, string good)
        {
            var attached = 0;
            foreach (var part in For(host)) attached += AmountAdded(part, host, good);
            return AttachedRoomMath.BaseLimit(host.LimitedAmount(good), attached) - host.AmountInStock(good) - host.ReservedCapacity(good);
        }

        // Storages of this building alone fill before shared ones, so a building uses as little shared room as it can.
        private int Part(Inventory host, IAttachedPart storage, string good, int stock)
        {
            int attached = 0, before = 0, capacity = 0;
            var passed = false;
            foreach (var other in For(host))
            {
                var added = AmountAdded(other, host, good);
                attached += added;
                if (other == storage)
                {
                    capacity = added;
                    passed = true;
                }
                else if (other.Shared == storage.Shared ? !passed : storage.Shared) before += added;
            }
            return AttachedRoomMath.Held(stock, host.LimitedAmount(good), attached, before, capacity);
        }
    }
}
