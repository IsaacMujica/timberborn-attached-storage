using System.Collections.Generic;
using Timberborn.BlockSystem;
using Timberborn.InventorySystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Tells the storages next to a building that is placed, finished or removed to look at their neighbours again, so
    /// that with "fast scan" on, idle storages do not tick at all. It also wakes every base game storage once in
    /// SweepTicks, for changes no event reports.
    /// Events replayed while the world loads are ignored (tens of thousands of objects in a big save): every storage starts marked anyway.
    /// </summary>
    public sealed class AttachedSupplyNeighbourhood : ILoadableSingleton, ITickableSingleton
    {
        private static readonly Vector3Int[] Sides =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
            new Vector3Int(0, 0, 0), // a cistern cover shares its cell with the building's floor
        };
        private const int SweepTicks = 250;
        private readonly List<AttachedSupply> _storages = new List<AttachedSupply>();
        private readonly AttachedSupplySettings _settings;
        private int _sweep;
        private readonly EventBus _eventBus;
        private readonly IBlockService _blockService;
        private bool _loaded; // set on the first game tick, after the load-time event replay

        public AttachedSupplyNeighbourhood(EventBus eventBus, IBlockService blockService, AttachedSupplySettings settings)
        {
            _settings = settings;
            _eventBus = eventBus;
            _blockService = blockService;
        }

        public void Load()
        {
            _eventBus.Register(this);
            if (!_settings.FastScan) AttachedRoom.EnsurePatched(); // off: patched from the start, as before 0.4.5.2
        }

        public void Add(AttachedSupply storage) => _storages.Add(storage);

        public void Remove(AttachedSupply storage) => _storages.Remove(storage);

        public void Tick()
        {
            _loaded = true;
            for (var i = _sweep; i < _storages.Count; i += SweepTicks) _storages[i].MarkDirty();
            _sweep = (_sweep + 1) % SweepTicks;
        }

        [OnEvent]
        public void OnBlockObjectSet(BlockObjectSetEvent e) => MarkAround(e.BlockObject);

        [OnEvent]
        public void OnBlockObjectUnset(BlockObjectUnsetEvent e) => MarkAround(e.BlockObject);

        [OnEvent]
        public void OnEnteredFinishedState(EnteredFinishedStateEvent e) => MarkAround(e.BlockObject);

        private void MarkAround(BlockObject changed)
        {
            if (!_loaded || changed == null) return;
            // Only something with inventories can be fed, so plants, paths and the like change nothing.
            if (_settings.FastScan && changed.GetComponent<Inventories>() == null) return;
            foreach (var c in changed.PositionedBlocks.GetAllCoordinates())
            {
                foreach (var side in Sides)
                {
                    foreach (var other in _blockService.GetObjectsAt(c + side))
                    {
                        if (other == changed) continue;
                        var supply = other.GetComponent<AttachedSupply>();
                        if (supply == null) continue;
                        supply.MarkDirty();
                        other.GetComponent<AttachedStorage>().MarkDirty(); // every storage has both
                    }
                }
            }
        }
    }
}
