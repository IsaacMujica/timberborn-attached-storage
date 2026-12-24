using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Tells the storages next to a building that is placed, finished or removed to look at their neighbours again, so
    /// that with "fast scan" on, idle storages do not search their surroundings every 25 ticks.
    /// Events replayed while the world loads are ignored (tens of thousands of objects in a big save): every storage starts marked anyway.
    /// </summary>
    public sealed class AttachedSupplyNeighbourhood : ILoadableSingleton, ITickableSingleton
    {
        private static readonly Vector3Int[] Sides =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
        };
        private readonly EventBus _eventBus;
        private readonly IBlockService _blockService;
        private bool _loaded; // set on the first game tick, after the load-time event replay

        public AttachedSupplyNeighbourhood(EventBus eventBus, IBlockService blockService)
        {
            _eventBus = eventBus;
            _blockService = blockService;
        }

        public void Load() => _eventBus.Register(this);

        public void Tick() => _loaded = true;

        [OnEvent]
        public void OnBlockObjectSet(BlockObjectSetEvent e) => MarkAround(e.BlockObject);

        [OnEvent]
        public void OnBlockObjectUnset(BlockObjectUnsetEvent e) => MarkAround(e.BlockObject);

        [OnEvent]
        public void OnEnteredFinishedState(EnteredFinishedStateEvent e) => MarkAround(e.BlockObject);

        private void MarkAround(BlockObject changed)
        {
            if (!_loaded || changed == null) return;
            foreach (var c in changed.PositionedBlocks.GetOccupiedCoordinates())
            {
                foreach (var side in Sides)
                {
                    foreach (var other in _blockService.GetObjectsAt(c + side))
                    {
                        if (other != changed) other.GetComponent<AttachedSupply>()?.MarkDirty();
                    }
                }
            }
        }
    }
}
