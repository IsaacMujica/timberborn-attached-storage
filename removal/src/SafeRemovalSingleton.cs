using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bindito.Core;
using Timberborn.BlockSystem;
using Timberborn.Common;
using Timberborn.EntitySystem;
using Timberborn.GameFactionSystem;
using Timberborn.SingletonSystem;
using Timberborn.WorldPersistence;
using Timberborn.WorldSerialization;
using UnityEngine;

namespace SafeRemoval
{
    [Context("Game")]
    internal class SafeRemovalConfigurator : Configurator
    {
        protected override void Configure()
        {
            Bind<SafeRemovalSingleton>().AsSingleton();
        }
    }

    /// Entities are written before singletons, and singletons load before entities, so both hooks see the full entity list.
    internal class SafeRemovalSingleton : ISaveableSingleton, ILoadableSingleton
    {
        private static readonly string Key = typeof(SafeRemovalSingleton).Assembly.GetName().Name;
        private static readonly FieldInfo EntitiesField =
            typeof(SerializedWorld).GetField("_entities", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly ISerializedWorldSupplier _serializedWorldSupplier;
        private readonly EntityRegistry _entityRegistry;
        private readonly IBlockService _blockService;
        private readonly FactionService _factionService;

        public SafeRemovalSingleton(ISerializedWorldSupplier serializedWorldSupplier, EntityRegistry entityRegistry, IBlockService blockService,
            FactionService factionService)
        {
            _serializedWorldSupplier = serializedWorldSupplier;
            _entityRegistry = entityRegistry;
            _blockService = blockService;
            _factionService = factionService;
        }

        public void Save(ISingletonSaver singletonSaver)
        {
            try
            {
                var worldField = singletonSaver.GetType().GetField("_serializedWorld", BindingFlags.Instance | BindingFlags.NonPublic);
                var world = (SerializedWorld)worldField.GetValue(singletonSaver);
                CreateRewriter(_factionService.Current.Id).Store(world, GetEntities(world));
            }
            catch (Exception exception)
            {
                // The save stays complete and loads with the mod; it only loses the stand-ins.
                Debug.LogError($"[{Key}] Saved without stand-ins, so keep the mod installed for this save: {exception}");
            }
        }

        public void Load()
        {
            var world = _serializedWorldSupplier.Get();
            // Restoring does not use the map, and the faction may not be known yet.
            var rewriter = CreateRewriter(null);
            if (world != null && rewriter.HasStoredBuildings(world))
            {
                Debug.Log($"[{Key}] Restored {rewriter.Restore(world, GetEntities(world))} buildings.");
            }
        }

        private WorldRewriter CreateRewriter(string factionId)
        {
            return new WorldRewriter(Key, StandInMap.ReadEmbedded(factionId), GetSurroundings, GetScrapRuins);
        }

        private ScrapRuins GetScrapRuins(IReadOnlyDictionary<Guid, int> scrapById)
        {
            var ruins = scrapById.Keys.ToDictionary(id => _entityRegistry.GetEntity(id).GetComponent<BlockObject>());
            // A ruin that carries a building has to stay as a carrier, and so do the ruins below it.
            var carrying = new HashSet<BlockObject>();
            var toCheck = new Queue<BlockObject>(ruins.Keys.Where(ruin => GetObjectsOn(ruin).Any(other => !ruins.ContainsKey(other))));
            while (toCheck.Count > 0)
            {
                var ruin = toCheck.Dequeue();
                if (!carrying.Add(ruin)) continue;
                foreach (var tile in ruin.PositionedBlocks.GetFoundationCoordinates())
                {
                    foreach (var below in _blockService.GetObjectsAt(tile + Vector3Int.back))
                    {
                        if (ruins.ContainsKey(below) && below.PositionedBlocks.HasStackableBlockAt(tile + Vector3Int.back)) toCheck.Enqueue(below);
                    }
                }
            }

            var pieces = ruins.Where(ruin => !carrying.Contains(ruin.Key)).Select(ruin => new ScrapPiece(
                ruin.Key.PositionedBlocks.GetOccupiedCoordinates().ToList(), ruin.Key.PositionedBlocks.GetFoundationCoordinates().ToList(),
                scrapById[ruin.Value])).ToList();
            var columns = ScrapColumns.Plan(pieces, cell => _blockService.GetObjectsAt(cell).All(other => ruins.ContainsKey(other) && !carrying.Contains(other)));
            return new ScrapRuins(columns, carrying.Select(ruin => ruins[ruin]).ToHashSet());
        }

        private IEnumerable<BlockObject> GetObjectsOn(BlockObject building)
        {
            return building.PositionedBlocks.GetOccupiedStackableBlocks()
                .SelectMany(block => _blockService.GetStackedObjectsWithUndergroundAt(block.Coordinates.Above())).Where(other => other != building);
        }

        private Surroundings GetSurroundings(Guid entityId)
        {
            var building = _entityRegistry.GetEntity(entityId).GetComponent<BlockObject>();
            var blocks = building.PositionedBlocks;
            return new Surroundings(
                blocks.GetOccupiedCoordinates().Any(cell => HasOther(_blockService.GetObjectsAt(cell), building)),
                blocks.GetOccupiedStackableBlocks().Any(block => HasOther(_blockService.GetStackedObjectsWithUndergroundAt(block.Coordinates.Above()), building)),
                blocks.GetOccupiedStackableBlocks().Any(block => _blockService.GetObjectsAt(block.Coordinates).Any(other => other != building && other.PositionedBlocks.HasStackableBlockAt(block.Coordinates))),
                blocks.GetOccupiedStackableBlocks().Any(block => HasOther(_blockService.GetObjectsAt(block.Coordinates.Above()), building)));
        }

        private static bool HasOther(IEnumerable<BlockObject> objects, BlockObject building)
        {
            return objects.Any(other => other != building);
        }

        private static List<SerializedEntity> GetEntities(SerializedWorld world)
        {
            return EntitiesField?.GetValue(world) as List<SerializedEntity>
                   ?? throw new InvalidOperationException("This game version stores entities differently; update the mod.");
        }
    }
}
