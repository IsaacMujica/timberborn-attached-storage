using System;
using System.Collections.Generic;
using System.IO;
using Timberborn.Coordinates;

namespace SafeRemoval
{
    /// One base-game building, a grid of 1x1 ones, or a stack of such grids.
    public class StandIn
    {
        public string TemplateName { get; }
        public int TilesX { get; }
        public int TilesY { get; }
        public int Levels { get; }
        /// The building on the highest level; the same as TemplateName unless the rule names another.
        public string TopTemplateName { get; }
        /// The front left tile stays free on every level, for houses with their door in the corner.
        public bool OpenCorner { get; }
        /// Another building in place of the lowest one on one tile of the grid. Null when the grid is complete.
        public StandInTile Exchanged { get; }
        public bool IsTiled => TilesX * TilesY * Levels > 1 || Exchanged != null;

        private StandIn(string templateName, int tilesX, int tilesY, int levels, string topTemplateName, bool openCorner, StandInTile exchanged)
        {
            TemplateName = templateName;
            TilesX = tilesX;
            TilesY = tilesY;
            Levels = levels;
            TopTemplateName = topTemplateName;
            OpenCorner = openCorner;
            Exchanged = exchanged;
        }

        /// "Stock.Folktails", "Stock.Folktails*3x3", or for 5 levels of 1 high buildings "Stock.Folktails*3x1x5",
        /// with another one as the highest level "Stock.Folktails*3x1x5^Top.Folktails"; a "!" in front keeps the corner open,
        /// with a turned building on one tile of a single level "Stock.Folktails*2x2+Other.Folktails@0,1,Cw180"
        public static StandIn Parse(string text)
        {
            var openCorner = text.StartsWith("!", StringComparison.Ordinal);
            var gridAndTile = text.TrimStart('!').Split('+');
            var topAndRest = gridAndTile[0].Split('^');
            var parts = topAndRest[0].Split('*');
            var tiles = parts.Length > 1 ? parts[1].Split('x') : new[] { "1", "1" };
            return new StandIn(parts[0], int.Parse(tiles[0]), int.Parse(tiles[1]), tiles.Length > 2 ? int.Parse(tiles[2]) : 1,
                topAndRest.Length > 1 ? topAndRest[1] : parts[0], openCorner,
                gridAndTile.Length > 1 ? StandInTile.Parse(gridAndTile[1]) : null);
        }
    }

    /// A building on one tile, turned on its own. Tile and turn are those of the unturned, unmirrored mod building.
    public class StandInTile
    {
        public string TemplateName { get; }
        public int X { get; }
        public int Y { get; }
        public Orientation Orientation { get; }

        private StandInTile(string templateName, int x, int y, Orientation orientation)
        {
            TemplateName = templateName;
            X = x;
            Y = y;
            Orientation = orientation;
        }

        /// "Stock.Folktails@0,1,Cw180"
        public static StandInTile Parse(string text)
        {
            var nameAndPlace = text.Split('@');
            var place = nameAndPlace[1].Split(',');
            return new StandInTile(nameAndPlace[0], int.Parse(place[0]), int.Parse(place[1]), (Orientation)Enum.Parse(typeof(Orientation), place[2]));
        }
    }

    /// What the save holds in place of one mod building.
    public class StandInRule
    {
        /// Null when nothing in the base game fits.
        public StandIn Closest { get; }

        /// Closest needs parts of the cells that the mod building leaves free, so nothing else may be in them.
        public bool ClosestNeedsFreeCells { get; }

        /// Used instead of Closest when something stands on the building. Null when Closest does for both.
        public StandIn Carrier { get; }

        /// The carrier is left out when another building in the same cells carries the load as well: a ruin wall and a
        /// ruin floor share a tile, and two platforms would not fit there.
        public bool CarrierNeedsFreeTop { get; }

        /// A map ruin with scrap metal: it becomes ruin columns, together with the ruins above and beside it.
        public bool IsScrapRuin { get; }

        private StandInRule(StandIn closest, bool closestNeedsFreeCells, StandIn carrier, bool carrierNeedsFreeTop, bool isScrapRuin)
        {
            IsScrapRuin = isScrapRuin;
            Closest = closest;
            ClosestNeedsFreeCells = closestNeedsFreeCells;
            Carrier = carrier;
            CarrierNeedsFreeTop = carrierNeedsFreeTop;
        }

        /// "", "Closest", "Closest?" (needs free cells) or "~" (map ruin with scrap metal), each optionally followed by ";Carrier" or ";Carrier?" (needs a free top)
        public static StandInRule Parse(string text)
        {
            var parts = text.Split(';');
            var isScrapRuin = parts[0] == "~";
            var closest = isScrapRuin ? "" : parts[0].TrimEnd('?');
            return new StandInRule(closest.Length == 0 ? null : StandIn.Parse(closest), parts[0].EndsWith("?"),
                parts.Length > 1 ? StandIn.Parse(parts[1].TrimEnd('?')) : null, parts.Length > 1 && parts[1].EndsWith("?"), isScrapRuin);
        }
    }

    public class StandInMap
    {
        private const string FactionPrefix = "@";
        private const string GoodPrefix = "good:";
        private const string OldNamePrefix = "old:";
        private const string RenamedPrefix = "renamed:";
        private const string ComponentPrefix = "component:";

        public Dictionary<string, StandInRule> Buildings { get; } = new Dictionary<string, StandInRule>();

        /// Goods that exist only with the mod.
        public HashSet<string> Goods { get; } = new HashSet<string>();

        /// Names that this DLL had in earlier builds. Saves keep the originals under the name of the DLL that wrote them.
        public List<string> OldNames { get; } = new List<string>();

        /// Buildings that got a new template name, by their old one. The game knows old names from BackwardCompatibleTemplateNames,
        /// but gives one to another mod when that mod has a building of that name.
        public Dictionary<string, string> Renamed { get; } = new Dictionary<string, string>();

        /// Objects with one of these saved components are left out of the save's town and return with the mod.
        public List<string> StoredComponents { get; } = new List<string>();

        /// One "ModTemplate=rule", "good:ModGood", "old:EarlierDllName", "renamed:OldTemplate=NewTemplate" or "component:SavedComponent" per line.
        /// Building lines below "@Faction" replace the ones above when that faction is played; the other kinds always count.
        public static StandInMap Parse(TextReader reader, string factionId = null)
        {
            var map = new StandInMap();
            var section = new HashSet<string>();
            var applies = true;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.StartsWith(FactionPrefix, StringComparison.Ordinal))
                {
                    applies = line.Substring(FactionPrefix.Length) == factionId;
                    section.Clear();
                }
                else if (line.StartsWith(GoodPrefix, StringComparison.Ordinal))
                {
                    map.Goods.Add(line.Substring(GoodPrefix.Length));
                }
                else if (line.StartsWith(OldNamePrefix, StringComparison.Ordinal))
                {
                    map.OldNames.Add(line.Substring(OldNamePrefix.Length));
                }
                else if (line.StartsWith(RenamedPrefix, StringComparison.Ordinal))
                {
                    var names = line.Substring(RenamedPrefix.Length).Split('=');
                    if (names.Length != 2 || names[0].Length == 0 || names[1].Length == 0) throw new FormatException("Not a renamed line: " + line);
                    map.Renamed.Add(names[0], names[1]);
                }
                else if (line.StartsWith(ComponentPrefix, StringComparison.Ordinal))
                {
                    map.StoredComponents.Add(line.Substring(ComponentPrefix.Length));
                }
                else if (line.Length > 0 && line[0] != '#')
                {
                    var parts = line.Split('=');
                    if (parts.Length != 2) throw new FormatException("Not a stand-in line: " + line);
                    if (!section.Add(parts[0])) throw new FormatException("Two stand-in lines for " + parts[0]);
                    var rule = StandInRule.Parse(parts[1]);
                    if (applies) map.Buildings[parts[0]] = rule;
                }
            }
            return map;
        }

        public static StandInMap ReadEmbedded(string factionId)
        {
            using (var stream = typeof(StandInMap).Assembly.GetManifestResourceStream("standins.txt")
                                ?? throw new InvalidOperationException("standins.txt is missing from " + typeof(StandInMap).Assembly.GetName().Name))
            using (var reader = new StreamReader(stream))
            {
                return Parse(reader, factionId);
            }
        }
    }
}
