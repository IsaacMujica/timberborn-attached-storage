using Timberborn.BlockSystem;
using Timberborn.TemplateSystem;

namespace TimberbornAttachedStorage
{
    /// <summary>Attached storage can only be placed touching a building that has inventories (under, beside or on top).</summary>
    public sealed class AttachedStorageValidator : IBlockObjectValidator
    {
        private readonly IBlockService _blockService;

        public AttachedStorageValidator(IBlockService blockService) => _blockService = blockService;

        public bool IsValid(BlockObject blockObject, out string errorMessage)
        {
            errorMessage = string.Empty;
            // Only new placements: on load, buildings come in batches, so the host may not be in the block service yet.
            if (!blockObject.IsPreview) return true;
            if (!AttachedStorageRules.IsAttachedStorage(blockObject)) return true;
            if (AttachedStorageRules.TouchesHost(_blockService, blockObject)) return true;
            errorMessage = "Attached storage must fit a building that uses what it holds: under one with no underground part, against a wall, or on a roof.";
            return false;
        }
    }
}
