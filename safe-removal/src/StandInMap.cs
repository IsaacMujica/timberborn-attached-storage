using System;
using System.Collections.Generic;
using System.IO;

namespace SafeRemoval
{
    /// One base-game building, or a grid of 1x1 ones.
    public class StandIn
    {
        public string TemplateName { get; }
        public int TilesX { get; }
        public int TilesY { get; }
        public bool IsTiled => TilesX * TilesY > 1;

        private StandIn(string templateName, int tilesX, int tilesY)
        {
            TemplateName = templateName;
            TilesX = tilesX;
            TilesY = tilesY;
        }

        /// "Stock.Folktails" or "Stock.Folktails*3x3"
        public static StandIn Parse(string text)
        {
            var parts = text.Split('*');
            var tiles = parts.Length > 1 ? parts[1].Split('x') : new[] { "1", "1" };
            return new StandIn(parts[0], int.Parse(tiles[0]), int.Parse(tiles[1]));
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

        private StandInRule(StandIn closest, bool closestNeedsFreeCells, StandIn carrier)
        {
            Closest = closest;
            ClosestNeedsFreeCells = closestNeedsFreeCells;
            Carrier = carrier;
        }

        /// "", "Closest", "Closest?" (needs free cells), each optionally followed by ";Carrier"
        public static StandInRule Parse(string text)
        {
            var parts = text.Split(';');
            var closest = parts[0].TrimEnd('?');
            return new StandInRule(closest.Length == 0 ? null : StandIn.Parse(closest), parts[0].EndsWith("?"),
                parts.Length > 1 ? StandIn.Parse(parts[1]) : null);
        }
    }

    public class StandInMap
    {
        private const string GoodPrefix = "good:";

        public Dictionary<string, StandInRule> Buildings { get; } = new Dictionary<string, StandInRule>();

        /// Goods that exist only with the mod.
        public HashSet<string> Goods { get; } = new HashSet<string>();

        /// One "ModTemplate=rule" or "good:ModGood" per line.
        public static StandInMap Parse(TextReader reader)
        {
            var map = new StandInMap();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.StartsWith(GoodPrefix, StringComparison.Ordinal))
                {
                    map.Goods.Add(line.Substring(GoodPrefix.Length));
                }
                else if (line.Length > 0 && line[0] != '#')
                {
                    var parts = line.Split('=');
                    map.Buildings.Add(parts[0], StandInRule.Parse(parts[1]));
                }
            }
            return map;
        }

        public static StandInMap ReadEmbedded()
        {
            using (var stream = typeof(StandInMap).Assembly.GetManifestResourceStream("standins.txt")
                                ?? throw new InvalidOperationException("standins.txt is missing from " + typeof(StandInMap).Assembly.GetName().Name))
            using (var reader = new StreamReader(stream))
            {
                return Parse(reader);
            }
        }
    }
}
