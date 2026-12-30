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
    /// An emergency battery for the powered building behind it, see <see cref="AttachedBattery"/>. Power in hp, charge in hph.
    /// The parts are names of model nodes that show the charge; leave a name empty when the model has no such part.
    /// </summary>
    public sealed record AttachedBatterySpec : ComponentSpec
    {
        [Serialize] public int Capacity { get; init; }
        /// <summary>Charge of a new one: its builders wind it up.</summary>
        [Serialize] public int StartCharge { get; init; }
        [Serialize] public int RechargePower { get; init; }
        /// <summary>Hangs SinkDistance lower when empty; RopePart is stretched to reach it.</summary>
        [Serialize] public string SinkingPart { get; init; }
        [Serialize] public string RopePart { get; init; }
        [Serialize] public float RopeLength { get; init; }
        [Serialize] public float SinkDistance { get; init; }
        /// <summary>Turns by PointerDegrees from full to empty.</summary>
        [Serialize] public string PointerPart { get; init; }
        [Serialize] public float PointerDegrees { get; init; }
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
