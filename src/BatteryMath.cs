using System;

namespace TimberbornAttachedStorage
{
    /// <summary>Rules of the emergency battery, without game types so they can be tested outside the game. Power in hp, charge in hph.</summary>
    public static class BatteryMath
    {
        /// <summary>With "Keep for emergencies" the battery works only while the grid gives less than this part of the power.</summary>
        public const float EmergencyBelow = 0.5f;

        /// <summary>
        /// Part of the building's power (0 to 1) the battery gives while the grid gives <paramref name="grid"/>. An idle building
        /// (demand 0) is offered all that is missing, because it only starts work when it has power; that uses no charge.
        /// </summary>
        public static float Share(float grid, bool emergencyOnly, float charge, int demand, float hours)
        {
            if (charge <= 0f || grid >= 1f || (emergencyOnly && grid >= EmergencyBelow)) return 0f;
            var missing = 1f - Math.Max(grid, 0f);
            var needed = missing * demand * hours;
            return needed > charge ? missing * charge / needed : missing;
        }

        /// <summary>Charge used in that time.</summary>
        public static float Used(float share, int demand, float hours) => share * demand * hours;

        /// <summary>
        /// Whole hp taken to recharge: never more than the grid has to spare, so it can't cause a shortage. The last part of a
        /// tick may ask for 1 hp more than fits; the charge is cut at the capacity.
        /// </summary>
        public static int Recharge(int rate, int spare, float room, float hours)
        {
            if (room <= 0f || hours <= 0f) return 0;
            return Math.Max(0, Math.Min(Math.Min(rate, spare), (int)Math.Min(Math.Ceiling(room / hours), int.MaxValue)));
        }
    }
}
