using System.Collections.Generic;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.Coordinates;
using Timberborn.EntitySystem;
using Timberborn.InventorySystem;
using Timberborn.MechanicalSystem;
using Timberborn.Stockpiles;
using Timberborn.TemplateSystem;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>Which buildings are attached storage, and what they touch.</summary>
    public static class AttachedStorageRules
    {
        // The 37 built-in storages are recognized by template name; other mods use AttachedStorageSpec.
        private static readonly string[] Templates = { "UndergroundCistern", "UndergroundValve", "RoofCistern", "SideCistern", "CrateStack", "PalletLoad", "LeanToRack", "RoofCrate", "UndergroundLarder", "RoofLogRack", "UndergroundBin", "SupplyTank", "SupplyShed" };
        private static readonly Vector3Int[] Sides =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
        };

        private static readonly string[] SizedPrefixes = { "TankStore", "CrateStore", "RackStore" };

        /// <summary>Footprint as "XxYxZ" (e.g. "1x1x2"), as in its name: the same however the building is turned.</summary>
        public static string Dimensions(BlockObject blockObject)
        {
            var min = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
            var max = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
            foreach (var c in blockObject.PositionedBlocks.GetOccupiedCoordinates())
            {
                min = Vector3Int.Min(min, c);
                max = Vector3Int.Max(max, c);
            }
            var size = max - min + Vector3Int.one;
            var turnedSideways = blockObject.Orientation == Orientation.Cw90 || blockObject.Orientation == Orientation.Cw270;
            return turnedSideways ? size.y + "x" + size.x + "x" + size.z : size.x + "x" + size.y + "x" + size.z;
        }

        /// <summary>"MediumTank.Folktails" -> "Medium tank", for the log and for buildings without a name.</summary>
        public static string PlainLabel(string templateName)
        {
            var name = (templateName ?? "Storage").Split('.')[0];
            var spaced = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])", " ").ToLowerInvariant();
            return char.ToUpperInvariant(spaced[0]) + spaced.Substring(1);
        }

        /// <summary>Text key of a built-in storage's short name for the building window, e.g. "Valve cistern"; the sizes share one.</summary>
        public static string ShortKey(string shortName)
        {
            foreach (var prefix in SizedPrefixes)
            {
                if (shortName.StartsWith(prefix)) return "AttachedStorage.Short." + prefix;
            }
            return "AttachedStorage.Short." + shortName;
        }

        /// <summary>The building's name in the player's language, for the rows of base game and other mods' storage.</summary>
        public static string NameOf(BlockObject storage) =>
            storage.GetComponent<LabeledEntity>()?.DisplayName ?? PlainLabel(storage.GetComponent<TemplateSpec>()?.TemplateName);

        public static bool IsAttachedStorage(string templateName) => ShortName(templateName) != null;

        public static bool IsAttachedStorage(BlockObject storage) =>
            storage.GetComponent<AttachedStorageSpec>() != null || IsAttachedStorage(storage.GetComponent<TemplateSpec>()?.TemplateName);

        /// <summary>Whether the storage may hold its building's products: all built-in ones, and spec ones that list "Output".</summary>
        public static bool CanOutput(BlockObject storage)
        {
            var spec = storage.GetComponent<AttachedStorageSpec>();
            return spec == null || (!spec.Modes.IsDefault && spec.Modes.Contains("Output"));
        }

        /// <summary>Whether the building lets storage hold its products: yes without a host spec, else its OutputAllowed.</summary>
        public static bool AllowsOutput(BlockObject host) => host.GetComponent<AttachedStorageHostSpec>()?.OutputAllowed ?? true;

        /// <summary>Most storages per building inventory from its host spec; 0 means no limit.</summary>
        public static int MaxAttachments(BlockObject host) => host.GetComponent<AttachedStorageHostSpec>()?.MaxAttachments ?? 0;

        // The face it fits on, if both the storage's and the building's specs allow that face.
        private static string AllowedFit(BlockObject storage, BlockObject host)
        {
            var face = Fit(storage, host);
            if (face == null) return null;
            var faces = storage.GetComponent<AttachedStorageSpec>()?.Faces ?? default;
            if (!faces.IsDefaultOrEmpty && !faces.Contains(face)) return null;
            faces = host.GetComponent<AttachedStorageHostSpec>()?.AllowedFaces ?? default;
            return faces.IsDefaultOrEmpty || faces.Contains(face) ? face : null;
        }

        /// <summary>"UndergroundCistern.Folktails" gives "UndergroundCistern"; null when it is not attached storage.</summary>
        public static string ShortName(string templateName)
        {
            if (string.IsNullOrEmpty(templateName)) return null;
            var dot = templateName.IndexOf('.');
            var name = dot < 0 ? templateName : templateName.Substring(0, dot);
            if (System.Array.IndexOf(Templates, name) >= 0) return name;
            // Sized storages: TankStore1x1x2, CrateStore3x1x1, RackStore3x3x1 ...
            foreach (var prefix in SizedPrefixes)
            {
                if (name.StartsWith(prefix)) return name;
            }
            return null;
        }

        /// <summary>
        /// A building the storage can attach to: it has inventories and is not itself storage. Piles of recovered goods and
        /// felled trees have an inventory that gives every good, and a storage may be built over such a pile, so only buildings count.
        /// </summary>
        public static bool IsHost(BlockObject other) =>
            other.GetComponent<BuildingSpec>() != null && other.GetComponent<Stockpile>() == null && other.GetComponent<Inventories>() != null;

        /// <summary>
        /// Fills targets with the enabled input (or, for output, product) inventories of finished buildings touching the storage,
        /// and all with every inventory of those buildings, switched on or not.
        /// </summary>
        public static void TouchingInputs(IBlockService blockService, BlockObject storage, List<Inventory> targets, bool output,
            HashSet<Inventory> all)
        {
            targets.Clear();
            all.Clear();
            foreach (var other in Neighbours(blockService, storage))
            {
                if (!other.IsFinished || !IsHost(other) || AllowedFit(storage, other) == null) continue;
                if (output && !AllowsOutput(other)) continue;
                var inventories = other.GetComponent<Inventories>();
                foreach (var inventory in inventories.AllInventories) all.Add(inventory);
                foreach (var inventory in inventories.EnabledInventories)
                {
                    if ((output ? inventory.IsOutput : inventory.IsInput) && !targets.Contains(inventory)) targets.Add(inventory);
                }
            }
        }

        /// <summary>True when a building (finished or not) touches the storage on a side, the top or the bottom.</summary>
        /// <summary>True when the building takes at least one good the storage can hold (a water-only building gets no log storage).</summary>
        public static bool Shares(BlockObject storage, BlockObject host)
        {
            var output = CanOutput(storage) && AllowsOutput(host);
            // shortcut: if the preview has no inventory yet, only the shape is checked; the storage then adds nothing to such a host.
            var own = storage.GetComponent<Stockpile>()?.Inventory;
            if (own == null) return true;
            foreach (var inventory in WorkingInventories(host))
            {
                if (!inventory.IsInput && !(output && inventory.IsOutput)) continue;
                foreach (var allowed in inventory.AllowedGoods)
                {
                    var good = allowed.StorableGood.GoodId;
                    if (!inventory.Takes(good) && !(output && inventory.Gives(good))) continue;
                    foreach (var held in own.AllowedGoods)
                    {
                        if (held.StorableGood.GoodId == good) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// The inventories the building works with. On a construction site they exist but are still off, and the only enabled
        /// one holds the building materials ("ConstructionSite", the game's ConstructionSiteInventoryInitializer).
        /// </summary>
        private static IEnumerable<Inventory> WorkingInventories(BlockObject host)
        {
            foreach (var inventory in host.GetComponent<Inventories>().AllInventories)
            {
                if (host.IsFinished ? inventory.Enabled : inventory.ComponentName != "ConstructionSite") yield return inventory;
            }
        }

        /// <summary>
        /// Fills goods with what the touching buildings, finished or not, take (or, for output, make) and the storage can hold.
        /// False when it touches no building it fits.
        /// </summary>
        public static bool PlannedGoods(IBlockService blockService, BlockObject storage, bool output, List<string> goods)
        {
            goods.Clear();
            var own = storage.GetComponent<Stockpile>()?.Inventory;
            if (own == null) return false;
            var touches = false;
            foreach (var other in Neighbours(blockService, storage))
            {
                if (!IsHost(other) || AllowedFit(storage, other) == null) continue;
                touches = true;
                if (output && !AllowsOutput(other)) continue;
                foreach (var inventory in WorkingInventories(other))
                {
                    foreach (var held in own.AllowedGoods)
                    {
                        var good = held.StorableGood.GoodId;
                        if ((output ? inventory.Gives(good) : inventory.Takes(good)) && !goods.Contains(good)) goods.Add(good);
                    }
                }
            }
            return touches;
        }

        /// <summary>
        /// For new placements only: whether the storage fits a building it touches that takes one of its goods. Under a pump
        /// or a pool it doesn't. Storage placed there by an older version stays attached, so the other scans don't ask.
        /// </summary>
        public static bool TouchesHost(IBlockService blockService, BlockObject storage)
        {
            foreach (var other in Neighbours(blockService, storage))
            {
                if (!IsHost(other)) continue;
                var face = AllowedFit(storage, other);
                if (face == null || (face == "Under" && ReachesBelow(other.PositionedBlocks, other.CoordinatesAtBaseZ.z))) continue;
                if (Shares(storage, other)) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a part of the building is below its ground level: a pump's pipe or a pool's basin. The game marks those
        /// blocks as occupied, not as Underground.
        /// </summary>
        public static bool ReachesBelow(PositionedBlocks blocks, int ground)
        {
            foreach (var block in blocks.GetAllBlocks())
            {
                if (block.Coordinates.z < ground && (block.IsOccupied || block.Underground)) return true;
            }
            return false;
        }

        /// <summary>
        /// The powered building behind an emergency battery that passes the check, the first by position when there are more; null
        /// when there is none. Generators, batteries and shafts are part of the grid, so they never count.
        /// </summary>
        public static BlockObject PoweredHost(IBlockService blockService, BlockObject battery, System.Predicate<BlockObject> accepts)
        {
            BlockObject best = null;
            foreach (var other in Neighbours(blockService, battery))
            {
                if (!UsesPower(other) || Fit(battery, other) != "Side" || !accepts(other)) continue;
                if (best == null || Before(other.Coordinates, best.Coordinates)) best = other;
            }
            return best;
        }

        private static bool UsesPower(BlockObject other)
        {
            var node = other.GetComponent<MechanicalNode>();
            return node != null && node.IsConsumer && !node.IsGenerator && !node.IsBattery && !node.IsShaft
                   && other.GetComponent<BuildingSpec>() != null;
        }

        private static bool Before(Vector3Int a, Vector3Int b) =>
            a.z != b.z ? a.z < b.z : a.x != b.x ? a.x < b.x : a.y < b.y;

        /// <summary>For new placements: whether a battery, finished or not, already stands at this building for it.</summary>
        public static bool HasBattery(IBlockService blockService, BlockObject host)
        {
            var node = host.GetComponent<MechanicalNode>();
            foreach (var other in Neighbours(blockService, host))
            {
                var battery = other.IsPreview ? null : other.GetComponent<AttachedBattery>();
                if (battery != null && (battery.Host == null || battery.Host == node) && Fit(other, host) == "Side") return true;
            }
            return false;
        }

        private static IEnumerable<BlockObject> Neighbours(IBlockService blockService, BlockObject storage)
        {
            var own = new HashSet<Vector3Int>(storage.PositionedBlocks.GetOccupiedCoordinates());
            var seen = new HashSet<BlockObject>();
            var cells = new HashSet<Vector3Int>(own); // own cells too: the cistern cover shares its cell with the building's floor
            foreach (var c in own)
            {
                foreach (var side in Sides) cells.Add(c + side);
            }
            foreach (var n in cells)
            {
                foreach (var other in blockService.GetObjectsAt(n))
                {
                    if (other != storage && seen.Add(other)) yield return other;
                }
            }
        }

        /// <summary>
        /// "Under", "Top" or "Side" when the storage fits the building's model there, else null:
        /// under the building only if the building has no underground part; on top only on a roof block (Top occupation);
        /// beside it only against a wall block (Corners occupation).
        /// </summary>
        public static string Fit(BlockObject storage, BlockObject host) => Fit(storage, host, true);

        /// <summary>
        /// True when the storage stands against a building's wall with a side that is not its flat back, and fits no other
        /// building it touches. If it fits one, turning it is no help: it needs another good or the other mode.
        /// </summary>
        public static bool TouchesWithWrongSide(IBlockService blockService, BlockObject storage)
        {
            var wrong = false;
            foreach (var other in Neighbours(blockService, storage))
            {
                if (!IsHost(other)) continue;
                if (Fit(storage, other) != null) return false;
                wrong |= Fit(storage, other, false) == "Side";
            }
            return wrong;
        }

        private static string Fit(BlockObject storage, BlockObject host, bool backOnly)
        {
            var up = new Vector3Int(0, 0, 1);
            var back = backOnly ? Back(storage) : null;
            string side = null;
            foreach (var c in storage.PositionedBlocks.GetOccupiedCoordinates())
            {
                // Under: the storage reaches into (cistern cover) or right below one of the building's ground blocks.
                if (BlockAt(host, c + up, out _) || BlockAt(host, c, out _)) return HasUnderground(host) ? null : "Under";
                if (BlockAt(host, c - up, out var below)) return IsRoof(below) ? "Top" : null;
                for (var i = 0; i < 4 && side == null; i++)
                {
                    if (back.HasValue && Sides[i] != back.Value) continue; // only its flat back touches the wall
                    if (BlockAt(host, c + Sides[i], out var wall) && (wall.Occupation & BlockOccupations.Corners) != 0) side = "Side";
                }
            }
            return side;
        }

        private static readonly HashSet<Vector3Int> BackCells = new HashSet<Vector3Int>(); // reused; main thread only

        /// <summary>
        /// The side opposite the entrance of a built-in storage: its flat back, the only side that goes against a wall.
        /// Null for other mods' storages (spec Faces decide) and storages without an entrance.
        /// </summary>
        private static Vector3Int? Back(BlockObject storage)
        {
            if (!storage.HasEntrance || (ShortName(storage.GetComponent<TemplateSpec>()?.TemplateName) == null
                && storage.GetComponent<AttachedBatterySpec>() == null)) return null;
            // The entrance cell just outside the footprint (the spec's (0,-1)); the side it touches is the front.
            var own = BackCells;
            own.Clear();
            foreach (var c in storage.PositionedBlocks.GetOccupiedCoordinates()) own.Add(c);
            var entrance = storage.PositionedEntrance;
            var outside = own.Contains(entrance.Coordinates) ? entrance.DoorstepCoordinates : entrance.Coordinates;
            for (var i = 0; i < 4; i++)
            {
                if (own.Contains(outside - Sides[i])) return -Sides[i];
            }
            return null;
        }

        /// <summary>Label for the building window; "Attached" if the storage no longer fits.</summary>
        public static string Position(BlockObject storage, BlockObject host) => Fit(storage, host) ?? "Attached";

        private static bool BlockAt(BlockObject host, Vector3Int c, out Block block) => host.PositionedBlocks.TryGetBlock(c, out block);

        // Some buildings free the Top occupation so things can stand on the roof; a stackable block is a roof too.
        private static bool IsRoof(Block block) =>
            (block.Occupation & BlockOccupations.Top) != 0 || block.Stackable != BlockStackable.None;

        private static bool HasUnderground(BlockObject host)
        {
            foreach (var block in host.PositionedBlocks.GetAllBlocks())
            {
                if (block.Underground) return true;
            }
            return false;
        }
    }
}
