using System.Text;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class BuiltInKnowledgePacksAndPresets
{
    public static readonly (int SourceIndex, int TargetIndex, double Weight)[] DefaultPositiveTrustEdges =
    [
        (1, 0, 0.85),
        (2, 0, 0.70),
        (2, 1, 0.30),
        (3, 0, 0.65),
        (4, 1, 0.55),
        (5, 2, 0.45),
        (6, 0, 0.50),
        (7, 1, 0.40),
        (8, 2, 0.35),
        (9, 0, 0.45),
    ];

    public static readonly KnowledgePackManifest[] KnowledgePacks =
    [
        CreateKnowledgePack(
            "intochat/kp-zettelkasten-epistemic-memory",
            "1.0.0",
            nodeCount: 1_280,
            edgeCount: 4_860),
        CreateKnowledgePack(
            "intochat/kp-dotnet11-native-aot-systems",
            "1.0.0",
            nodeCount: 1_140,
            edgeCount: 4_320),
        CreateKnowledgePack(
            "intochat/kp-orleans-distributed-actors",
            "1.0.0",
            nodeCount: 1_060,
            edgeCount: 3_980),
        CreateKnowledgePack(
            "intochat/kp-digitalbrain-dgi-physics",
            "1.0.0",
            nodeCount: 980,
            edgeCount: 3_640),
        CreateKnowledgePack(
            "intochat/kp-clean-architecture-ddd-refactoring",
            "1.0.0",
            nodeCount: 920,
            edgeCount: 3_410),
        CreateKnowledgePack(
            "intochat/kp-devcontainer-secops-custody",
            "1.0.0",
            nodeCount: 860,
            edgeCount: 3_120),
        CreateKnowledgePack(
            "intochat/kp-polyglot-persistence-data-engineering",
            "1.0.0",
            nodeCount: 840,
            edgeCount: 2_980),
        CreateKnowledgePack(
            "intochat/kp-flutter-sdui-desktop-craft",
            "1.0.0",
            nodeCount: 790,
            edgeCount: 2_840),
        CreateKnowledgePack(
            "intochat/kp-autonomous-swe-verification-egm",
            "1.0.0",
            nodeCount: 740,
            edgeCount: 2_610),
        CreateKnowledgePack(
            "intochat/kp-multimodal-creative-mcp-orchestration",
            "1.0.0",
            nodeCount: 680,
            edgeCount: 2_420),
    ];

    public static readonly SoftwareSkillPackage[] Presets =
    [
        CreatePreset(
            skillId: "intochat/preset-fullstack-release",
            title: "Fullstack Release Operator",
            summary: "Coordinates .NET 11 build, Orleans grain verification, and release gating.",
            icon: "rocket",
            scriptId: "preset.fullstack-release.gate",
            scriptSource: "Brain.On<ReleaseRequested>(ctx => ctx.Emit(new ReleaseGateChecked(\"fullstack-release\")));",
            ruleSubject: "release-gate",
            ruleText: "Always run Release build and unit verification before approving a fullstack release."),
        CreatePreset(
            skillId: "intochat/preset-creative-campaign",
            title: "Creative Campaign Operator",
            summary: "Coordinates ArtCraft asset generation, brand consistency checks, and campaign handoff.",
            icon: "palette",
            scriptId: "preset.creative-campaign.flow",
            scriptSource: "Brain.On<CampaignRequested>(ctx => ctx.Emit(new CampaignBriefPrepared(\"creative-campaign\")));",
            ruleSubject: "brand-consistency",
            ruleText: "Keep campaign assets aligned with approved palette and typography rules before publishing."),
    ];

    public static readonly MarketplaceSourceDescriptor[] DefaultSources =
    [
        new(
            SourceId: "local",
            DisplayName: "Local",
            Tier: MarketplaceSourceTiers.Local,
            RepositoryUrl: "local://brain/marketplace",
            RequireBddVerification: false,
            Enabled: true),
        new(
            SourceId: "private",
            DisplayName: "Private",
            Tier: MarketplaceSourceTiers.Private,
            RepositoryUrl: "https://registry.private.intochat.local",
            RequireBddVerification: true,
            Enabled: true),
        new(
            SourceId: "official",
            DisplayName: "Official Store (BDD Verified)",
            Tier: MarketplaceSourceTiers.Official,
            RepositoryUrl: "https://store.intochat.ai",
            RequireBddVerification: true,
            Enabled: true),
    ];

    private static KnowledgePackManifest CreateKnowledgePack(string name, string schemaVersion, long nodeCount, long edgeCount)
    {
        var packCid = ShardCid.Compute(Encoding.UTF8.GetBytes($"pack:{name}:v{schemaVersion}"));
        var csrDigest = ShardCid.Compute(Encoding.UTF8.GetBytes($"csr:{name}:v{schemaVersion}"));
        var signature = Encoding.UTF8.GetBytes($"sig:{name}:{packCid.Value[..16]}");
        return new KnowledgePackManifest(
            PackCid: packCid,
            PublisherBrainId: new BrainId("intochat"),
            Name: name,
            SchemaVersion: schemaVersion,
            CsrBinaryDigest: csrDigest,
            NodeCount: nodeCount,
            EdgeCount: edgeCount,
            PublishedAtUtc: DateTimeOffset.UnixEpoch,
            PublisherSignature: signature);
    }

    private static SoftwareSkillPackage CreatePreset(
        string skillId,
        string title,
        string summary,
        string icon,
        string scriptId,
        string scriptSource,
        string ruleSubject,
        string ruleText)
    {
        var scripts = new[] { new SoftwareBehaviorScript(scriptId, scriptSource) };
        var ownerRules = new[] { new SoftwareOwnerRule(ruleSubject, ruleText, Importance: 9) };
        var manifest = new SoftwareSkillManifest(
            SkillId: skillId,
            Publisher: "intochat",
            Version: "1.0.0",
            Title: title,
            Summary: summary,
            Icon: icon,
            Category: "Preset",
            RequiredEntityContracts: [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: ownerRules.Length,
            ScriptCount: scripts.Length,
            FeatureCount: 0,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: DateTimeOffset.UnixEpoch,
            ScreenAppKeys: null,
            OwnerRuleCount: ownerRules.Length);
        var digest = SoftwareSkillPackage.ComputeDigest(manifest, [], [], null, scripts, [], ownerRules);
        var signedManifest = manifest with { Sha256 = digest };
        return new SoftwareSkillPackage(
            Manifest: signedManifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: scripts,
            FeatureFiles: [],
            EvalCertificate: new EvalCertificate(),
            PublisherSignatureBase64: Convert.ToBase64String(Encoding.UTF8.GetBytes($"preset-sig:{skillId}")),
            Sha256: digest,
            OwnerRules: ownerRules);
    }
}
