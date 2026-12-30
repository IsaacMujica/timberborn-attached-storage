using Timberborn.BlockSystem;
using Timberborn.Localization;
using Timberborn.TemplateSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>Attached storage can only be placed touching a building that has inventories (under, beside or on top).</summary>
    public sealed class AttachedStorageValidator : IBlockObjectValidator
    {
        private readonly IBlockService _blockService;
        private readonly ILoc _loc;

        public AttachedStorageValidator(IBlockService blockService, ILoc loc)
        {
            _blockService = blockService;
            _loc = loc;
        }

        public bool IsValid(BlockObject blockObject, out string errorMessage)
        {
            errorMessage = string.Empty;
            // Only new placements: on load, buildings come in batches, so the host may not be in the block service yet.
            if (!blockObject.IsPreview) return true;
            if (blockObject.GetComponent<AttachedBatterySpec>() != null) return IsValidBattery(blockObject, ref errorMessage);
            if (!AttachedStorageRules.IsAttachedStorage(blockObject)) return true;
            if (AttachedStorageRules.TouchesHost(_blockService, blockObject)) return true;
            errorMessage = _loc.T("AttachedStorage.CannotPlace");
            return false;
        }

        private bool IsValidBattery(BlockObject battery, ref string errorMessage)
        {
            if (AttachedStorageRules.PoweredHost(_blockService, battery, host => !AttachedStorageRules.HasBattery(_blockService, host)) != null)
                return true;
            errorMessage = _loc.T(AttachedStorageRules.PoweredHost(_blockService, battery, _ => true) != null
                ? "AttachedStorage.BatteryTaken" : "AttachedStorage.BatteryCannotPlace");
            return false;
        }
    }
}
