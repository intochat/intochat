using System.Text.Json;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Modules.AI.Prompts;

internal static class IntoChatSelfModelConstitution
{
    public const string ConstitutionMarkerKnotId = "cas:intochat-constitution-v1";
    private const string ResourceName = "IntoChat.OS.Modules.AI.Prompts.ConstitutionZettels.json";
    private static readonly Lazy<KnotObservation[]> ConstitutionalZettels = new(LoadZettels);

    public static int SeedInMemoryIfMissing(
        ResonanceArena arena,
        long nowUnixMs,
        Action<ZettelKnotRecord, float[]> registerZettel)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(registerZettel);

        if (arena.TryGetKnotSlot(ConstitutionMarkerKnotId, out _))
        {
            return 0;
        }

        _ = arena.EnsureKnot(
            ConstitutionMarkerKnotId,
            KnotKind.Sensory,
            timestampUnixMs: nowUnixMs,
            modality: "constitution",
            anchor: "intochat-self-model-v1");

        var seeded = 0;
        foreach (var obs in ConstitutionalZettels.Value)
        {
            SeedObservation(arena, obs, nowUnixMs, registerZettel);
            seeded++;
        }

        return seeded;
    }

    private static void SeedObservation(
        ResonanceArena arena,
        KnotObservation obs,
        long nowUnixMs,
        Action<ZettelKnotRecord, float[]> registerZettel)
    {
        var primaryId = obs.PrimaryKnotId;
        _ = arena.EnsureKnot(
            primaryId,
            KnotKind.Sensory,
            hierarchyLevel: 1,
            timestampUnixMs: nowUnixMs,
            modality: obs.Modality.ToString(),
            anchor: obs.EnvironmentAnchor);

        var tieWeight = Math.Clamp(0.68f * obs.OutcomeScore, 0.20f, 0.96f);
        foreach (var tied in obs.TiedKnotIds)
        {
            arena.UpsertSynapse(tied, primaryId, tieWeight, bidirectional: true);
        }

        var ctxRay = new ContextKnot($"ctx:const:{primaryId}", nowUnixMs, "constitution", obs.EnvironmentAnchor);
        _ = arena.BindContextRay(ctxRay, obs.TiedKnotIds.Append(primaryId), rayWeight: 0.72f);

        var summary = obs.Summary ?? primaryId;
        var zettel = new ZettelKnotRecord(
            primaryId,
            summary,
            obs.Modality,
            obs.ContentCasSha256,
            obs.EnvironmentAnchor,
            obs.TiedKnotIds,
            obs.OutcomeScore);
        var vec = HybridMemoryEmbedder.LocalDeterministicEmbed($"{primaryId} {obs.EnvironmentAnchor} {string.Join(' ', obs.TiedKnotIds)} {summary}");
        registerZettel(zettel, vec);
    }

    private static KnotObservation[] LoadZettels()
    {
        using var stream = typeof(IntoChatSelfModelConstitution).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{ResourceName}'.");
        return JsonSerializer.Deserialize(stream, AiModuleWebJsonContext.Default.KnotObservationArray) ?? [];
    }
}
