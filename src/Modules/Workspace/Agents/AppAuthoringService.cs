using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;

namespace IntoChat.Treg;

public enum AuthoredCapabilityKind
{
    Specialist = 0,
    Skill = 1,
    Experience = 2,
    App = 3,
}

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

public static class AppAuthoringService
{
    public static AuthoredCapability AuthorSpecialist(SpecialistDraft draft, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var result = SpecialistAuthoring.PrepareCreate(draft, brainId);
        if (!result.Succeeded) { throw new InvalidDataException(result.Error ?? "Invalid specialist."); }
        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return new(AuthoredCapabilityKind.Specialist, id, result.Handle, result.Title ?? manifest.Title, manifest, bundle);
    }

    public static AuthoredCapability AuthorSkillFromMarkdown(
        string? fileName, string? markdown, string? handleOverride = null, string[]? toolSourcesOverride = null,
        string? memoryScopeOverride = null, bool includeTregSlot = false, string? brainId = null)
    {
        var result = SpecialistAuthoring.PrepareSkillImport(fileName, markdown, handleOverride, toolSourcesOverride, memoryScopeOverride, includeTregSlot, brainId);
        if (!result.Succeeded) { throw new InvalidDataException(result.Error ?? "Invalid SKILL.md."); }
        var manifest = result.Manifest!;
        var id = result.AppId!;
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var pub = (brainId ?? "local").Trim().ToLowerInvariant();
        var skillId = $"{pub}/{id.Trim().ToLowerInvariant()}";
        ExperienceBehaviorScript[] scripts = [new(id, "// SKILL.md authored instructions are represented by the agent manifest.")];
        var skillManifest = new SkillManifest(skillId, pub, "1.0.0", manifest.Title, manifest.Description, manifest.Icon ?? "sparkles",
            manifest.Category ?? "Skills", [], 0, 0, 0, scripts.Length, 0, 0L, string.Empty, DateTimeOffset.UtcNow);
        var digest = SkillBundle.ComputeDigest(skillManifest, [], [], new GiExportedExpertisePack(skillId, 0, [], []), scripts, []);
        var skill = new SkillBundle(skillManifest with { Sha256 = digest }, [], [], new(skillId, 0, [], []), scripts, [],
            new(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, 0, 0, DateTimeOffset.UtcNow, string.Empty, string.Empty), string.Empty, digest);
        return new(AuthoredCapabilityKind.Skill, id, result.Handle, result.Title ?? manifest.Title, manifest, bundle, skill);
    }

    public static AuthoredCapability AuthorReactiveSkill(
        string skillId, string csharpSource, string? featureText = null, string? title = null, string? summary = null,
        string publisher = "local", string[]? screenAppKeys = null, string[]? requiredContracts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var id = skillId.Contains('/', StringComparison.Ordinal) ? skillId[(skillId.LastIndexOf('/') + 1)..] : skillId;
        var manifest = new AppManifest(string.IsNullOrWhiteSpace(title) ? id : title, summary ?? string.Empty, [], [], [], Category: "Skills",
            Agent: new AppAgent(summary ?? string.Empty));
        var bundle = new AppBundle(id, "1.0.0", manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        var cleanPub = publisher.Trim().ToLowerInvariant();
        var canonicalSkillId = $"{cleanPub}/{id.Trim().ToLowerInvariant()}";
        ExperienceBehaviorScript[] scripts = [new(skillId, csharpSource)];
        ExperienceFeatureFile[] features = string.IsNullOrWhiteSpace(featureText) ? [] : [new("scenario.feature", featureText)];
        var skillManifest = new SkillManifest(canonicalSkillId, cleanPub, "1.0.0", manifest.Title, manifest.Description, "sparkles", "Skills",
            requiredContracts ?? [], 0, 0, 0, scripts.Length, features.Length, 0L, string.Empty, DateTimeOffset.UtcNow,
            screenAppKeys is { Length: > 0 } ? screenAppKeys : null, 0);
        var digest = SkillBundle.ComputeDigest(skillManifest, [], [], null, scripts, features);
        var skill = new SkillBundle(skillManifest with { Sha256 = digest }, [], [], null, scripts, features,
            new(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, features.Length, features.Length, DateTimeOffset.UtcNow, string.Empty, string.Empty),
            string.Empty, digest);
        return new(AuthoredCapabilityKind.Skill, id, null, manifest.Title, manifest, bundle, skill);
    }

    public static async Task<AuthoredCapability> AuthorFromDirectoryAsync(
        string directoryPath, string? publisherOverride = null, string? versionOverride = null,
        ISkillPackager? verifier = null, CancellationToken ct = default)
    {
        var skill = await SkillDirectoryPackager.PackDirectoryAsync(directoryPath, publisherOverride, versionOverride, ct).ConfigureAwait(false);
        if (verifier is not null && await verifier.VerifyAsync(skill, ct).ConfigureAwait(false) is { Passed: false } scan)
        {
            throw new InvalidDataException($"Skill directory '{directoryPath}' failed verification: {string.Join("; ", scan.Findings)}");
        }

        var id = skill.Manifest.SkillId.Contains('/', StringComparison.Ordinal)
            ? skill.Manifest.SkillId[(skill.Manifest.SkillId.LastIndexOf('/') + 1)..]
            : skill.Manifest.SkillId;
        var manifest = new AppManifest(skill.Manifest.Title, skill.Manifest.Summary, [], [], [], skill.Manifest.Icon,
            Category: skill.Manifest.Category, Agent: new AppAgent(skill.Manifest.Summary));
        var bundle = new AppBundle(id, skill.Manifest.Version, manifest, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return new(AuthoredCapabilityKind.Skill, id, null, skill.Manifest.Title, manifest, bundle, skill);
    }
}
