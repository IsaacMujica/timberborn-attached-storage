using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.Coordinates;
using Timberborn.SerializationSystem;
using Timberborn.WorldSerialization;
using UnityEngine;

namespace SafeRemoval
{
    /// What the running game knows about the cells around a building.
    public readonly struct Surroundings
    {
        public bool SharesCells { get; }
        public bool CarriesObjects { get; }
        /// Another building in the same cells carries what stands on top as well.
        public bool SharesTop { get; }
        /// Something hangs in a cell right above, held from the side. A stairs needs that cell free.
        public bool HasSomethingAbove { get; }

        public Surroundings(bool sharesCells, bool carriesObjects, bool sharesTop = false, bool hasSomethingAbove = false)
        {
            SharesCells = sharesCells;
            CarriesObjects = carriesObjects;
            SharesTop = sharesTop;
            HasSomethingAbove = hasSomethingAbove;
        }
    }

    /// The ruin columns that replace map ruins, and the map ruins that something else stands on: those become their carrier.
    public class ScrapRuins
    {
        public IReadOnlyList<ScrapColumn> Columns { get; }
        public ICollection<Guid> Carrying { get; }

        public ScrapRuins(IReadOnlyList<ScrapColumn> columns, ICollection<Guid> carrying)
        {
            Columns = columns;
            Carrying = carrying;
        }
    }

    /// Moves mod buildings out of the entity list into a singleton the base game ignores, leaving base-game stand-ins, and back.
    public class WorldRewriter
    {
        private const string EntitiesProperty = "Entities";
        private const string InventoryPrefix = "Inventory:";
        private const string YielderPrefix = "Yielder:";
        /// A stock Gravity Battery refuses to load without its weight's position. 0 is what a newly built one has.
        private const string GravityBatteryPrefix = "GravityBattery.";
        private const string WeightComponent = "LayeredVerticalBlockObstacle";
        private const string WeightProperty = "OccupancyRange";
        private const string CounterComponent = "ResourceCounter";
        private const string CounterGoodProperty = "GoodId";
        /// Every faction has it. The counter's panel fails to open without a good.
        private const string CounterStandInGood = "Log";
        private const string SelectedGoodComponent = "SingleGoodAllower";

        private readonly string _key;
        private readonly string[] _keysToRead;
        private readonly StandInMap _map;
        private readonly Func<Guid, Surroundings> _getSurroundings;
        private readonly Func<IReadOnlyDictionary<Guid, int>, ScrapRuins> _getScrapRuins;

        /// key names both the singleton with the originals and the marker component on every stand-in.
        /// The map's old names are read the same way, but never written.
        /// getScrapRuins gets the map ruins with their scrap metal and finds the columns that replace them. Only maps with "~" need it.
        public WorldRewriter(string key, StandInMap map, Func<Guid, Surroundings> getSurroundings,
            Func<IReadOnlyDictionary<Guid, int>, ScrapRuins> getScrapRuins = null)
        {
            _key = key;
            _keysToRead = map.OldNames.Prepend(key).Distinct().ToArray();
            _map = map;
            _getSurroundings = getSurroundings;
            _getScrapRuins = getScrapRuins;
        }

        public bool HasStoredBuildings(SerializedWorld world)
        {
            return _keysToRead.Any(world.HasSingleton);
        }

        /// entities is the world's own list. It changes only after everything has been converted.
        public void Store(SerializedWorld world, List<SerializedEntity> entities)
        {
            var kept = new List<SerializedEntity>(entities.Count);
            var stored = new List<SerializedObject>();
            var scrap = entities.Where(entity => _map.Buildings.TryGetValue(entity.TemplateName, out var rule) && rule.IsScrapRuin)
                .ToDictionary(entity => entity.Id, GetScrap);
            var ruins = scrap.Count > 0 ? _getScrapRuins(scrap) : null;
            if (ruins != null) kept.AddRange(ruins.Columns.Select(CreateColumn));
            foreach (var entity in entities)
            {
                if (_map.Buildings.TryGetValue(entity.TemplateName, out var rule))
                {
                    stored.Add(Serialize(entity));
                    if (rule.IsScrapRuin && !ruins.Carrying.Contains(entity.Id)) continue;
                    var surroundings = _getSurroundings(entity.Id);
                    if (!IsFinished(entity))
                    {
                        // A finished stand-in would be a free building. Only a site that carries others gets one, as a site
                        // too, because the game deletes whatever has nothing below it.
                        if (NeedsCarrier(rule, surroundings)) kept.AddRange(CreateTiles(entity, rule.Carrier, false));
                    }
                    else if (ChooseStandIn(rule, surroundings) is StandIn standIn)
                    {
                        kept.AddRange(standIn.IsTiled ? CreateTiles(entity, standIn, true) : new[] { CreateSingle(entity, standIn) });
                    }
                }
                else if (_map.StoredComponents.Any(entity.HasComponent))
                {
                    stored.Add(Serialize(entity));
                }
                else if (CountsModGood(entity))
                {
                    stored.Add(Serialize(entity));
                    kept.Add(CreateCounter(entity));
                }
                else
                {
                    kept.Add(entity);
                }
            }
            if (stored.Count > 0)
            {
                world.GetOrAddSingleton(_key).SetArray(EntitiesProperty, stored.ToArray());
                Replace(entities, kept);
            }
        }

        public int Restore(SerializedWorld world, List<SerializedEntity> entities)
        {
            var keys = _keysToRead.Where(world.HasSingleton).ToArray();
            var restored = entities.Where(entity => !keys.Any(entity.HasComponent)).ToList();
            var known = new HashSet<Guid>(restored.Select(entity => entity.Id));
            var originals = keys.SelectMany(key => world.GetSingleton(key).GetArray<SerializedObject>(EntitiesProperty)).Select(Deserialize)
                .Where(entity => known.Add(entity.Id)).ToList();
            restored.AddRange(originals);
            Replace(entities, restored);
            return originals.Count;
        }

        private static StandIn ChooseStandIn(StandInRule rule, Surroundings surroundings)
        {
            if (NeedsCarrier(rule, surroundings))
            {
                return rule.Carrier;
            }
            return rule.ClosestNeedsFreeCells && surroundings.SharesCells ? null : rule.Closest;
        }

        private static bool NeedsCarrier(StandInRule rule, Surroundings surroundings)
        {
            var isLoaded = surroundings.CarriesObjects || rule.Closest?.Exchanged != null && surroundings.HasSomethingAbove;
            return isLoaded && rule.Carrier != null && !(rule.CarrierNeedsFreeTop && surroundings.SharesTop);
        }

        private static void Replace(List<SerializedEntity> entities, List<SerializedEntity> replacement)
        {
            entities.Clear();
            entities.AddRange(replacement);
        }

        private static bool IsFinished(SerializedEntity entity)
        {
            return !entity.HasComponent("BlockObjectState")
                   || entity.GetComponent("BlockObjectState").Value.GetOrDefault("Finished", true);
        }

        /// The base game's Resource Counter saves its good as plain text and stops the load when that good is gone.
        private bool CountsModGood(SerializedEntity entity)
        {
            return entity.HasComponent(CounterComponent)
                   && _map.Goods.Contains(entity.GetComponent(CounterComponent).Value.GetOrDefault(CounterGoodProperty, ""));
        }

        private SerializedEntity CreateCounter(SerializedEntity original)
        {
            var entity = new SerializedEntity(original.Id, original.TemplateName);
            foreach (var name in original.Components())
            {
                entity.AddComponent(name == CounterComponent ? CreateCounterSettings(original.GetComponent(name).Value) : original.GetComponent(name));
            }
            Mark(entity);
            return entity;
        }

        /// A copy, because the stored original shares its component data with the entity.
        private static SerializedComponent CreateCounterSettings(SerializedObject original)
        {
            var settings = new SerializedObject(original.Properties().ToDictionary(name => name, original.GetSerialized));
            settings.Set(CounterGoodProperty, CounterStandInGood);
            return new SerializedComponent(CounterComponent, settings);
        }

        /// Keeps the id, so workers and visitors still find their building.
        private SerializedEntity CreateSingle(SerializedEntity original, StandIn standIn)
        {
            var entity = new SerializedEntity(original.Id, standIn.TemplateName);
            foreach (var name in original.Components())
            {
                // The base-game building accepts other goods, so it starts empty and with no good selected.
                if (!name.StartsWith(InventoryPrefix, StringComparison.Ordinal) && name != SelectedGoodComponent)
                {
                    entity.AddComponent(original.GetComponent(name));
                }
            }
            if (standIn.TemplateName.StartsWith(GravityBatteryPrefix, StringComparison.Ordinal) && !entity.HasComponent(WeightComponent))
            {
                entity.GetOrAddComponent(WeightComponent).Value.Set(WeightProperty, 0f);
            }
            AddRequiredParts(entity);
            Mark(entity);
            return entity;
        }

        /// Some stock classes stop the load when their part is missing from the save, and the mod's own building may not have that class.
        /// They get what a newly built one has. Stand-ins without the class ignore it, so no list of buildings can go out of date.
        private static void AddRequiredParts(SerializedEntity entity)
        {
            if (!entity.HasComponent("GoodConsumingBuilding"))
            {
                entity.GetOrAddComponent("GoodConsumingBuilding").Value.SetArray("SuppliesLeft", Array.Empty<float>());
            }
            if (!entity.HasComponent("WorkshopRandomNeedApplier"))
            {
                entity.GetOrAddComponent("WorkshopRandomNeedApplier").Value.Set("ApplicationTriggerProgress", 0f);
            }
        }

        private IEnumerable<SerializedEntity> CreateTiles(SerializedEntity original, StandIn standIn, bool finished)
        {
            var placement = original.GetComponent("BlockObject").Value;
            var origin = placement.Get<Vector3Int>("Coordinates");
            var orientation = placement.GetOrDefault("Orientation", Orientation.Cw0);
            // A flipped building covers the same full rectangle, so the flip only matters for an open corner and an exchanged tile.
            var flipped = placement.GetOrDefault("Flipped", false);
            var openX = !standIn.OpenCorner ? -1 : flipped ? standIn.TilesX - 1 : 0;
            for (var x = 0; x < standIn.TilesX; x++)
            {
                for (var y = 0; y < standIn.TilesY; y++)
                {
                    if (x == openX && y == 0) continue;
                    for (var z = 0; z < standIn.Levels; z++)
                    {
                        var coordinates = origin + orientation.Transform(new Vector3Int(x, y, z));
                        var isExchanged = standIn.Exchanged is StandInTile other && z == 0 && other.X == (flipped ? standIn.TilesX - 1 - x : x) && other.Y == y;
                        var tile = isExchanged
                            ? CreateExchanged(standIn.Exchanged, coordinates, orientation, flipped)
                            : CreateTile(z == standIn.Levels - 1 ? standIn.TopTemplateName : standIn.TemplateName, coordinates);
                        if (!finished)
                        {
                            // Without its own progress the game takes a site as fully built.
                            tile.GetOrAddComponent("BlockObjectState").Value.Set("Finished", false);
                            tile.GetOrAddComponent("ConstructionSite").Value.Set("BuildTimeProgressInHours", 0f);
                        }
                        Mark(tile);
                        yield return tile;
                    }
                }
            }
        }

        private static int GetScrap(SerializedEntity entity)
        {
            var yielder = entity.Components().FirstOrDefault(name => name.StartsWith(YielderPrefix, StringComparison.Ordinal));
            return yielder == null ? 0 : entity.GetComponent(yielder).Value.Get<SerializedObject>("Yield").Get<int>("Amount");
        }

        private SerializedEntity CreateColumn(ScrapColumn column)
        {
            var entity = new SerializedEntity(Guid.NewGuid(), "RuinColumnH" + column.Height);
            entity.GetOrAddComponent("BlockObject").Value.Set("Coordinates", column.Coordinates);
            var yield = new SerializedObject();
            yield.Set("Good", "ScrapMetal");
            yield.Set("Amount", column.Scrap);
            entity.GetOrAddComponent(YielderPrefix + "Ruin").Value.Set("Yield", yield);
            // The game wants a look here. Different ones side by side, as on its own maps.
            entity.GetOrAddComponent("RuinModels").Value.Set("VariantId", "ABCDE"[(column.Coordinates.x * 2 + column.Coordinates.y * 3) % 5].ToString());
            Mark(entity);
            return entity;
        }

        private static SerializedEntity CreateTile(string templateName, Vector3Int coordinates)
        {
            var tile = new SerializedEntity(Guid.NewGuid(), templateName);
            tile.GetOrAddComponent("BlockObject").Value.Set("Coordinates", coordinates);
            return tile;
        }

        private static SerializedEntity CreateExchanged(StandInTile exchanged, Vector3Int coordinates, Orientation orientation, bool flipped)
        {
            var tile = CreateTile(exchanged.TemplateName, coordinates);
            var placement = tile.GetComponent("BlockObject").Value;
            // The game mirrors first and turns then, so a turn inside a mirrored building goes the other way round.
            var own = flipped ? (4 - (int)exchanged.Orientation) % 4 : (int)exchanged.Orientation;
            var turned = (Orientation)(((int)orientation + own) % 4);
            if (turned != Orientation.Cw0)
            {
                placement.Set("Orientation", turned);
            }
            if (flipped)
            {
                placement.Set("Flipped", true);
            }
            return tile;
        }

        private void Mark(SerializedEntity entity)
        {
            entity.GetOrAddComponent(_key).Value.Set("StandIn", true);
        }

        private static SerializedObject Serialize(SerializedEntity entity)
        {
            var components = new SerializedObject();
            foreach (var name in entity.Components())
            {
                components.Set(name, entity.GetComponent(name).Value);
            }
            var result = new SerializedObject();
            result.Set("Id", entity.Id);
            result.Set("Template", entity.TemplateName);
            result.Set("Components", components);
            return result;
        }

        private SerializedEntity Deserialize(SerializedObject stored)
        {
            var template = stored.Get<string>("Template");
            var entity = new SerializedEntity(stored.Get<Guid>("Id"), _map.Renamed.GetValueOrDefault(template, template));
            var components = stored.Get<SerializedObject>("Components");
            foreach (var name in components.Properties())
            {
                entity.AddComponent(new SerializedComponent(name, components.Get<SerializedObject>(name)));
            }
            return entity;
        }
    }
}
