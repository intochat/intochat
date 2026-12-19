using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private static (string Modality, bool IsStablePattern) ResolveResonanceKnotMetadata(
        string nodeId, int level, ResonanceArena arena, IReadOnlyDictionary<string, ZettelKnotRecord> zettelById, HashSet<string> patternKnotIds)
    {
        var isRule = nodeId.StartsWith("rule:", StringComparison.Ordinal);
        var isOverride = nodeId.StartsWith("override:", StringComparison.Ordinal);
        KnotSlot slot;
        bool hasSlot;
        lock (arena) { hasSlot = arena.TryGetNodeSlot(nodeId, out slot); }
        var (modality, zettelStable) = ResolveKnotModality(nodeId, level, isRule, isOverride, hasSlot, slot, zettelById);
        var slotStable = hasSlot && (slot.Kind is KnotKind.Rule or KnotKind.Abstraction || slot.HierarchyLevel > 0 || string.Equals(slot.Modality, nameof(KnotModality.StablePattern), StringComparison.OrdinalIgnoreCase));
        return (modality, isRule || isOverride || level > 0 || zettelStable || slotStable || patternKnotIds.Contains(nodeId));
    }

    private static (string Modality, bool ZettelStable) ResolveKnotModality(
        string nodeId, int level, bool isRule, bool isOverride, bool hasSlot, KnotSlot slot, IReadOnlyDictionary<string, ZettelKnotRecord> zettelById)
    {
        if (isRule) { return ("rule", false); }
        if (isOverride) { return ("override", false); }
        if (zettelById.TryGetValue(nodeId, out var zettel)) { return (MapZettelModality(zettel.Modality), zettel.Modality == KnotModality.StablePattern); }
        if (hasSlot && !string.IsNullOrWhiteSpace(slot.Modality))
        {
            return (slot.Modality.ToLowerInvariant() switch { "structuralref" => "code", "stablepattern" => "abstraction", "toolbinding" => "rule", "text" => "concept", var raw => raw }, false);
        }

        return (level > 0 ? "abstraction" : "concept", false);
    }

    private static string MapZettelModality(KnotModality modality) => modality switch
    {
        KnotModality.ToolBinding => "rule",
        KnotModality.StablePattern => "abstraction",
        KnotModality.StructuralRef => "code",
        KnotModality.Image => "image",
        KnotModality.Audio => "audio",
        KnotModality.Video => "video",
        KnotModality.Context => "context",
        KnotModality.Timestamp => "timestamp",
        _ => "concept",
    };
}
