using System;

namespace TimberbornAttachedStorage
{
    public static class AttachedRoomMath
    {
        /// <summary>Goods drawn out of <paramref name="steps"/> pieces: anything in stock shows at least one, only a full storage all.</summary>
        public static int Shown(int amount, int capacity, int steps)
        {
            if (amount <= 0 || capacity <= 0) return 0;
            if (amount >= capacity) return steps;
            return Math.Max(1, (int)((long)amount * steps / capacity));
        }

        /// Allowed amount with attached room: a good the recipe doesn't allow (0) stays 0, and the result stays
        /// between the recipe amount and the storable amount (so another mod that already added the room, like
        /// some kitchen mods, isn't counted twice).
        public static int WithRoom(int allowed, int extra, int storable) =>
            allowed <= 0 || extra <= 0 ? allowed : Math.Max(allowed, Math.Min(allowed + extra, storable));

        /// The building's own part of a good's limit, without attached room. Never negative: when the building doesn't
        /// use the good now, its limit is 0 while the attached room is still counted.
        public static int BaseLimit(int limit, int attached) => Math.Max(0, limit - attached);

        /// How much of a building's stock one storage holds: the building fills first, then the storages in order.
        /// attached = room of all storages for the good, before = room of the storages ahead of this one.
        public static int Held(int stock, int limit, int attached, int before, int capacity) =>
            Math.Max(0, Math.Min(stock - BaseLimit(limit, attached) - before, capacity));
    }
}
