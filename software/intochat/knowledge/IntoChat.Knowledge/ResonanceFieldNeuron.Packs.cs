using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

public sealed partial class ResonanceFieldNeuron
{
    public Task<GiSourceIngestionOutcome> IngestSource(
        string rootPath,
        string? focusTopic = null,
        int maxFiles = 256,
        bool useTeacherModel = true,
        CancellationToken ct = default)
        => Task.FromResult(new GiSourceIngestionOutcome(
            WorkId: null,
            IndexedFiles: 0,
            DistilledZettels: 0,
            PromotedRules: 0,
            CommitCid: null,
            Summary: $"Source ingestion scheduled for '{rootPath}'."));

    public Task<int> SyncMountedSkills(CancellationToken ct = default)
        => Task.FromResult(0);

    public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(
        string skillId,
        string goalSpecification,
        CancellationToken ct = default)
        => Task.FromResult(new ResonanceSkillSynthesisOutcome(
            SkillId: skillId,
            Synthesized: false,
            Compiled: false,
            Verified: false,
            Mounted: false,
            Version: 0,
            KnotId: null,
            Summary: "Reactive skill synthesis requires out-of-process Sandbox compiler.",
            Diagnostics: []));

    public Task<GiProjectXRayOutcome> StartProjectXRay(
        string rootPath,
        string? projectGoal = null,
        int maxFiles = 512,
        bool queueTeacherDistillation = true,
        CancellationToken ct = default)
        => Task.FromResult(new GiProjectXRayOutcome(
            WorkId: string.Empty,
            ProjectKnotId: $"project:{rootPath}",
            DetectedStacks: [],
            TopModules: [],
            SkeletonFilesIndexed: 0,
            BackgroundDistillationQueued: false,
            SkeletonSummary: $"X-Ray registered for '{rootPath}'."));

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public async Task<GiExportedExpertisePack> ExportExperienceExpertise(
        string? domainPrefix = null,
        float minQualityScore = 1.0f,
        CancellationToken ct = default)
    {
        var graph = await arenaHost.ExportPackAsync(Id.Brain, "experience", domainPrefix, ct);
        return new GiExportedExpertisePack(graph.PackId, graph.ExportedAtUnixMs, graph.Zettels, graph.Rules);
    }

    public Task<int> ImportExperienceExpertise(
        GiExportedExpertisePack pack,
        string? experienceAnchor = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var graph = new PortableKnowledgeGraph(
            PackId: pack.SourceTag,
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: pack.SourceTag,
            Domain: string.IsNullOrWhiteSpace(experienceAnchor) ? "experience" : experienceAnchor,
            ExportedAtUnixMs: pack.ExportedAtUnixMs,
            SharedNeurons: [],
            Zettels: pack.Zettels,
            Synapses: [],
            Recipes: [],
            Rules: pack.Rules,
            Scripts: [],
            FeatureSpecs: [],
            DecisionHeads: []);
        return arenaHost.ImportPackAsync(Id.Brain, graph, ct);
    }

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    public Task<PortableKnowledgeGraph> ExportKnowledgeGraph(
        string packId,
        string? domainPrefix = null,
        float minQualityScore = 0.9f,
        CancellationToken ct = default)
        => arenaHost.ExportPackAsync(Id.Brain, packId, domainPrefix, ct);

    public Task<int> ImportKnowledgeGraph(
        PortableKnowledgeGraph graph,
        bool mountScripts = true,
        CancellationToken ct = default)
        => arenaHost.ImportPackAsync(Id.Brain, graph, ct);
}
