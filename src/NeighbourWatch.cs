using System;
using System.Collections.Generic;
using Timberborn.InventorySystem;

namespace TimberbornAttachedStorage
{
    /// <summary>Calls back when an inventory of a neighbour building is switched on or off. Fill Found, then Update.</summary>
    internal sealed class NeighbourWatch
    {
        public readonly HashSet<Inventory> Found = new HashSet<Inventory>();
        private readonly HashSet<Inventory> _watched = new HashSet<Inventory>();
        private readonly List<Inventory> _gone = new List<Inventory>();
        private readonly Action _switched;

        public NeighbourWatch(Action switched) => _switched = switched;

        public void Update()
        {
            _gone.Clear();
            foreach (var inventory in _watched) if (!Found.Contains(inventory)) _gone.Add(inventory);
            foreach (var inventory in _gone)
            {
                _watched.Remove(inventory);
                inventory.InventoryEnabled -= OnSwitched;
                inventory.InventoryDisabled -= OnSwitched;
            }
            foreach (var inventory in Found)
            {
                if (!_watched.Add(inventory)) continue;
                inventory.InventoryEnabled += OnSwitched;
                inventory.InventoryDisabled += OnSwitched;
            }
        }

        public void Clear()
        {
            Found.Clear();
            Update();
        }

        private void OnSwitched(object sender, EventArgs e) => _switched();
    }
}
