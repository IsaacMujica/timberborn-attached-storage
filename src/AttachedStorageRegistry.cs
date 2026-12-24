using System.Collections.Generic;
using Timberborn.Goods;
using Timberborn.InventorySystem;

namespace TimberbornAttachedStorage
{
    /// <summary>A storage that adds room to a building: one row in that building's window.</summary>
    public interface IAttachedPart
    {
        string RowLabel { get; }
        IReadOnlyList<GoodAmount> AddedTo(Inventory host);
    }

    /// <summary>Per game: which attached storages currently add capacity to each building inventory (for the building window).</summary>
    public sealed class AttachedStorageRegistry
    {
        private static readonly List<IAttachedPart> None = new List<IAttachedPart>();
        private readonly Dictionary<Inventory, List<IAttachedPart>> _byHost = new Dictionary<Inventory, List<IAttachedPart>>();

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

        /// <summary>How much of the building's stock of a good is in this storage.</summary>
        public int Held(Inventory host, IAttachedPart storage, string good)
        {
            int attached = 0, before = 0, capacity = 0;
            foreach (var other in For(host))
            {
                var added = AmountAdded(other, host, good);
                if (other == storage)
                {
                    before = attached;
                    capacity = added;
                }
                attached += added;
            }
            return AttachedRoomMath.Held(host.AmountInStock(good), host.LimitedAmount(good), attached, before, capacity);
        }
    }
}
