using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bindito.Core;
using Timberborn.BlockSystem;
using Timberborn.Common;
using Timberborn.EntitySystem;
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
        private readonly WorldRewriter _rewriter;

        public SafeRemovalSingleton(ISerializedWorldSupplier serializedWorldSupplier, EntityRegistry entityRegistry, IBlockService blockService)
        {
            _serializedWorldSupplier = serializedWorldSupplier;
            _entityRegistry = entityRegistry;
            _blockService = blockService;
            _rewriter = new WorldRewriter(Key, StandInMap.ReadEmbedded(), GetSurroundings);
        }

        public void Save(ISingletonSaver singletonSaver)
        {
            try
            {
                var worldField = singletonSaver.GetType().GetField("_serializedWorld", BindingFlags.Instance | BindingFlags.NonPublic);
                var world = (SerializedWorld)worldField.GetValue(singletonSaver);
                _rewriter.Store(world, GetEntities(world));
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
            if (world != null && _rewriter.HasStoredBuildings(world))
            {
                Debug.Log($"[{Key}] Restored {_rewriter.Restore(world, GetEntities(world))} buildings.");
            }
        }

        private Surroundings GetSurroundings(Guid entityId)
        {
            var building = _entityRegistry.GetEntity(entityId).GetComponent<BlockObject>();
            var blocks = building.PositionedBlocks;
            return new Surroundings(
                blocks.GetOccupiedCoordinates().Any(cell => HasOther(_blockService.GetObjectsAt(cell), building)),
                blocks.GetOccupiedStackableBlocks().Any(block => HasOther(_blockService.GetStackedObjectsWithUndergroundAt(block.Coordinates.Above()), building)));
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
