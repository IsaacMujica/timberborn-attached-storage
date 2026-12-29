using System.Collections.Generic;
using Timberborn.GameDistricts;
using Timberborn.Hauling;
using Timberborn.InventorySystem;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// What a storage has in common with the buildings it is attached to: haulers reach and fill it through them, so
    /// "Prioritized by haulers" is the same on both sides, and it counts as connected while one of them is.
    /// </summary>
    internal sealed class HostLink
    {
        private readonly HaulPrioritizable _priority;
        private bool? _lastPriority;

        public HostLink(HaulPrioritizable priority) => _priority = priority;

        public bool Connected { get; private set; }

        /// <summary>
        /// Called on every scan, and by the storage's window on every frame: a click there also counts while the game is paused.
        /// </summary>
        public void SyncPriority(List<Inventory> hosts)
        {
            if (_priority == null) return;
            if (hosts.Count == 0)
            {
                _lastPriority = null; // attached again later: a first look again
                return;
            }
            var mine = _priority.Prioritized;
            if (!_lastPriority.HasValue)
            {
                // First look (load or new storage): prioritized if either side already is.
                foreach (var host in hosts)
                {
                    if (PriorityOf(host)?.Prioritized == true) mine = true;
                }
            }
            else if (mine == _lastPriority.Value)
            {
                // Unchanged here: follow a change made on the building.
                foreach (var host in hosts)
                {
                    var priority = PriorityOf(host);
                    if (priority != null && priority.Prioritized != mine) { mine = priority.Prioritized; break; }
                }
            }
            _priority.Prioritized = mine;
            foreach (var host in hosts)
            {
                var priority = PriorityOf(host);
                if (priority != null && priority.Prioritized != mine) priority.Prioritized = mine;
            }
            _lastPriority = mine;
        }

        /// <summary>Looks whether a building is connected to a district; true when that changed.</summary>
        public bool SyncConnection(List<Inventory> hosts)
        {
            var connected = false;
            foreach (var host in hosts)
            {
                if (host && host.GetComponent<DistrictBuilding>()?.InstantDistrict != null) { connected = true; break; }
            }
            if (connected == Connected) return false;
            Connected = connected;
            return true;
        }

        // A building found on the last scan may be gone by now.
        private static HaulPrioritizable PriorityOf(Inventory host) => host ? host.GetComponent<HaulPrioritizable>() : null;
    }
}
