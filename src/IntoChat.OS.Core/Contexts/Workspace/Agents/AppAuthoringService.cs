using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;

namespace IntoChat.Treg;

/// <summary>What the authoring service is building: a specialist agent, a skill/experience from SKILL.md, or a C# reactive skill.</summary>
public enum AuthoredCapabilityKind
{
    Specialist = 0,
    Skill = 1,
    Experience = 2,
    App = 3,
}

/// <summary>The product of authoring: a validated <see cref="AppManifest"/> plus the identity and bundle shape it becomes.</summary>
public sealed record AuthoredCapability(
    AuthoredCapabilityKind Kind,
    string AppId,
    string? Handle,
    string Title,
    AppManifest Manifest,
    AppBundle Bundle,
    SkillBundle? Skill = null)
{
    public CapabilityArtifactRef Artifact() => new($"authored/{AppId}", Kind, Bundle.Version);
}

public sealed record CapabilityArtifactRef(string Id, AuthoredCapabilityKind Kind, string Version);

/// <summary>
/// The single authoring service behind specialist creation, <c>SKILL.md</c> import and reactive skill packaging. It produces
/// one <see cref="AuthoredCapability"/> shape (manifest + bundle, plus a unified <see cref="SkillBundle"/> when the authored thing is
/// a skill or behavior pack) for every kind, so callers stop carrying parallel models. The pure static helpers
/// <see cref="SkillImport"/> and <see cref="SpecialistAuthoring"/> stay as frozen facades over the same code.
/// </summary>
public static class AppAuthoringService
{
    public static AuthoredCapability AuthorSpecialist(SpecialistDraft draft, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var result = SpecialistAuthoring.PrepareCreate(draft, brainId);
        if (!result.Succeeded)
        {
            throw new InvalidDataException(result.Error ?? "Invalid specialist.");
        }

        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return new AuthoredCapability(AuthoredCapabilityKind.Specialist, id, result.Handle, result.Title ?? manifest.Title, manifest, bundle);
    }

    public static AuthoredCapability AuthorSkillFromMarkdown(
        string? fileName,
        string? markdown,
        string? handleOverride = null,
        string[]? toolSourcesOverride = null,
        string? memoryScopeOverride = null,
        bool includeTregSlot = false,
        string? brainId = null)
    {
        var result = SpecialistAuthoring.PrepareSkillImport(
            fileName,
            markdown,
            handleOverride,
            toolSourcesOverride,
            memoryScopeOverride,
            includeTregSlot,
            brainId);
        if (!result.Succeeded)
        {
            throw new InvalidDataException(result.Error ?? "Invalid SKILL.md.");
        }

        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var pub = (brainId ?? "local").Trim().ToLowerInvariant();
        var skillId = $"{pub}/{id.Trim().ToLowerInvariant()}";
        ExperienceBehaviorScript[] scripts = [new(id, "// SKILL.md authored instructions are represented by the agent manifest.")];
        var skillManifest = new SkillManifest(
            SkillId: skillId,
            Publisher: pub,
            Version: "1.0.0",
            Title: manifest.Title,
            Summary: manifest.Description,
            Icon: manifest.Icon ?? "sparkles",
            Category: manifest.Category ?? "Skills",
            RequiredEntityContracts: [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: scripts.Length,
            FeatureCount: 0,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: DateTimeOffset.UtcNow);
        var digest = SkillBundle.ComputeDigest(skillManifest, [], [], new GiExportedExpertisePack(skillId, 0, [], []), scripts, []);
        var skill = new SkillBundle(
            Manifest: skillManifest with { Sha256 = digest },
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: new GiExportedExpertisePack(skillId, 0, [], []),
            Scripts: scripts,
            FeatureFiles: [],
            EvalCertificate: new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, 0, 0, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: digest);
        return new AuthoredCapability(
            AuthoredCapabilityKind.Skill,
            id,
            result.Handle,
            result.Title ?? manifest.Title,
            manifest,
            bundle,
            skill);
    }

    public static AuthoredCapability AuthorReactiveSkill(
        string skillId,
        string csharpSource,
        string? featureText = null,
        string? title = null,
        string? summary = null,
        string publisher = "local",
        string[]? screenAppKeys = null,
        string[]? requiredContracts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var id = skillId.Contains('/', StringComparison.Ordinal) ? skillId[(skillId.LastIndexOf('/') + 1)..] : skillId;
        var manifest = new AppManifest(
            string.IsNullOrWhiteSpace(title) ? id : title,
            summary ?? string.Empty,
            [],
            [],
            [],
            Category: "Skills",
            Agent: new AppAgent(Instructions: summary ?? string.Empty));
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var cleanPublisher = publisher.Trim().ToLowerInvariant();
        var canonicalSkillId = $"{cleanPublisher}/{id.Trim().ToLowerInvariant()}";
        ExperienceBehaviorScript[] scripts = [new(skillId, csharpSource)];
        ExperienceFeatureFile[] features = string.IsNullOrWhiteSpace(featureText) ? [] : [new("scenario.feature", featureText)];
        var skillManifest = new SkillManifest(
            SkillId: canonicalSkillId,
            Publisher: cleanPublisher,
            Version: "1.0.0",
            Title: manifest.Title,
            Summary: manifest.Description,
            Icon: "sparkles",
            Category: "Skills",
            RequiredEntityContracts: requiredContracts ?? [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: scripts.Length,
            FeatureCount: features.Length,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: DateTimeOffset.UtcNow,
            ScreenAppKeys: screenAppKeys is { Length: > 0 } ? screenAppKeys : null,
            OwnerRuleCount: 0);
        var digest = SkillBundle.ComputeDigest(skillManifest, [], [], null, scripts, features);
        var skill = new SkillBundle(
            Manifest: skillManifest with { Sha256 = digest },
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: scripts,
            FeatureFiles: features,
            EvalCertificate: new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, features.Length, features.Length, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: digest);
        return new AuthoredCapability(
            AuthoredCapabilityKind.Skill,
            id,
            null,
            manifest.Title,
            manifest,
            bundle,
            skill);
    }
}
