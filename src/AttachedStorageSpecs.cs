using System.Collections.Immutable;
using Timberborn.BlueprintSystem;

namespace System.Runtime.CompilerServices
{
    // init accessors on netstandard2.1
    internal static class IsExternalInit { }
}

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Put on a storage building's blueprint (next to its StockpileSpec) to make it attached storage, without a change to this mod.
    /// Capacity and good type come from the stockpile itself.
    /// <code>"AttachedStorageSpec": { "Faces": ["Side", "Top", "Under"], "Modes": ["Input", "Output"] }</code>
    /// </summary>
    public sealed record AttachedStorageSpec : ComponentSpec
    {
        /// <summary>Where it may attach: "Side", "Top", "Under". Empty: all three.</summary>
        [Serialize] public ImmutableArray<string> Faces { get; init; }

        /// <summary>"Input" (extra room for what the building takes) and/or "Output" (room for what it makes). Empty: Input only.</summary>
        [Serialize] public ImmutableArray<string> Modes { get; init; }
    }

    /// <summary>
    /// Optional, on a building that storage attaches to. A building without it keeps the default rules: any face, no limit,
    /// output allowed. With it, output needs "OutputAllowed": true.
    /// <code>"AttachedStorageHostSpec": { "MaxAttachments": 4, "AllowedFaces": ["Side", "Top"], "OutputAllowed": true }</code>
    /// </summary>
    public sealed record AttachedStorageHostSpec : ComponentSpec
    {
        /// <summary>Most storages that may add room to one of its inventories; 0 means no limit.</summary>
        [Serialize] public int MaxAttachments { get; init; }

        /// <summary>Faces storage may attach on: "Side", "Top", "Under". Empty: all three.</summary>
        [Serialize] public ImmutableArray<string> AllowedFaces { get; init; }

        /// <summary>Whether storage in Output mode may hold this building's products.</summary>
        [Serialize] public bool OutputAllowed { get; init; }
    }
}
