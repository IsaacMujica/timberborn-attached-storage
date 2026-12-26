using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SafeRemoval
{
    /// A map ruin of the mod: the cells it uses, those that need something below them, and the scrap metal left in it.
    public class ScrapPiece
    {
        public IReadOnlyList<Vector3Int> Cells { get; }
        public IReadOnlyCollection<Vector3Int> Foundation { get; }
        public int Scrap { get; }

        public ScrapPiece(IReadOnlyList<Vector3Int> cells, IReadOnlyCollection<Vector3Int> foundation, int scrap)
        {
            Cells = cells;
            Foundation = foundation;
            Scrap = scrap;
        }
    }

    /// One ruin column of the base game with what it holds.
    public readonly struct ScrapColumn
    {
        public Vector3Int Coordinates { get; }
        public int Height { get; }
        public int Scrap { get; }

        public ScrapColumn(Vector3Int coordinates, int height, int scrap)
        {
            Coordinates = coordinates;
            Height = height;
            Scrap = scrap;
        }
    }

    /// Keeps the scrap metal of map ruins in a save without the mod, in ruin columns of the base game on the same tiles.
    /// A column holds 15 per level and has at most 8 levels, so of ruins with several pieces per cell a part is left out.
    public static class ScrapColumns
    {
        public const int PerLevel = 15;
        private const int Highest = 8;

        private class Place
        {
            public Vector3Int Bottom;
            public int Levels;
            public int Scrap;
            public int Room => Levels * PerLevel - Scrap;
        }

        /// isFree: nothing else stands in this cell
        public static List<ScrapColumn> Plan(IReadOnlyCollection<ScrapPiece> pieces, Func<Vector3Int, bool> isFree)
        {
            var places = FindPlaces(pieces, isFree);
            foreach (var piece in pieces.Where(piece => piece.Scrap > 0))
            {
                var own = piece.Cells.Select(cell => places.TryGetValue(cell, out var place) ? place : null).Where(place => place != null)
                    .Distinct().OrderBy(place => place.Room).ToList();
                var left = piece.Scrap;
                for (var k = 0; k < own.Count; k++)
                {
                    // The places with the least room come first, so what doesn't fit goes on to the others.
                    var share = Math.Min(own[k].Room, (left + own.Count - k - 1) / (own.Count - k));
                    own[k].Scrap += share;
                    left -= share;
                }
            }

            return places.Values.Distinct().Where(place => place.Scrap > 0)
                .Select(place => new ScrapColumn(place.Bottom, (place.Scrap + PerLevel - 1) / PerLevel, place.Scrap)).ToList();
        }

        private static Dictionary<Vector3Int, Place> FindPlaces(IReadOnlyCollection<ScrapPiece> pieces, Func<Vector3Int, bool> isFree)
        {
            var foundation = new HashSet<Vector3Int>(pieces.SelectMany(piece => piece.Foundation));
            var places = new Dictionary<Vector3Int, Place>();
            foreach (var cell in pieces.SelectMany(piece => piece.Cells).Distinct().Where(isFree).OrderBy(cell => cell.z))
            {
                if (places.TryGetValue(cell + Vector3Int.back, out var below))
                {
                    if (below.Levels < Highest) below.Levels++;
                    places[cell] = below;
                }
                else if (foundation.Contains(cell))
                {
                    places[cell] = new Place { Bottom = cell, Levels = 1 };
                }
            }

            return places;
        }
    }
}
