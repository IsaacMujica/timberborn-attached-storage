using System;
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
        private readonly Action _connectionChanged;
        private readonly List<DistrictBuilding> _watched = new List<DistrictBuilding>();
        private bool? _lastPriority;

        public HostLink(HaulPrioritizable priority, Action connectionChanged)
        {
            _priority = priority;
            _connectionChanged = connectionChanged;
        }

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

        /// <summary>
        /// Looks whether a building is connected to a district, now and whenever the game changes that: after a load the game
        /// connects the buildings later than it calls the storages, and while it is paused there is no tick to look again.
        /// </summary>
        public void SyncConnection(List<Inventory> hosts)
        {
            StopWatching();
            foreach (var host in hosts)
            {
                var building = host ? host.GetComponent<DistrictBuilding>() : null;
                if (building == null) continue;
                building.ReassignedInstantDistrict += OnReassigned;
                _watched.Add(building);
            }
            UpdateConnection();
        }

        /// <summary>For a storage that is being removed: no more calls.</summary>
        public void StopWatching()
        {
            foreach (var building in _watched) building.ReassignedInstantDistrict -= OnReassigned;
            _watched.Clear();
        }

        private void OnReassigned(object sender, EventArgs e) => UpdateConnection();

        private void UpdateConnection()
        {
            var connected = false;
            foreach (var building in _watched)
            {
                if (building && building.InstantDistrict != null) { connected = true; break; }
            }
            if (connected == Connected) return;
            Connected = connected;
            _connectionChanged();
        }

        // A building found on the last scan may be gone by now.
        private static HaulPrioritizable PriorityOf(Inventory host) => host ? host.GetComponent<HaulPrioritizable>() : null;
    }
}
