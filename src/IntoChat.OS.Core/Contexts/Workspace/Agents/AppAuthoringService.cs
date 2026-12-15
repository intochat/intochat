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
    ExperienceBundle? Experience = null)
{
    public CapabilityArtifactRef Artifact() => new($"authored/{AppId}", Kind, Bundle.Version);
}

public sealed record CapabilityArtifactRef(string Id, AuthoredCapabilityKind Kind, string Version);

/// <summary>
/// The single authoring service behind specialist creation, <c>SKILL.md</c> import and reactive skill packaging. It produces
/// one <see cref="AuthoredCapability"/> shape (manifest + bundle, plus an experience bundle when the authored thing is an
/// experience or skill-with-features) for every kind, so callers stop carrying parallel models. The pure static helpers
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
        var experience = ExperienceBundle.FromExportedExpertise(
            new GiExportedExpertisePack("authored/skill", 0, [], []),
            publisher: brainId ?? "local",
            slug: id,
            version: "1.0.0",
            title: manifest.Title,
            summary: manifest.Description,
            icon: manifest.Icon ?? "sparkles",
            category: manifest.Category ?? "Skills",
            scripts: [new ExperienceBehaviorScript(id, "// SKILL.md authored instructions are represented by the agent manifest.")],
            featureFiles: [],
            ownerRules: []);
        return new AuthoredCapability(
            AuthoredCapabilityKind.Skill,
            id,
            result.Handle,
            result.Title ?? manifest.Title,
            manifest,
            bundle,
            experience);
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
        var experience = new ExperienceBundle(
            new ExperienceManifest(
                ExperienceId: $"{publisher}/{id}",
                Publisher: publisher,
                Version: "1.0.0",
                Title: manifest.Title,
                Summary: manifest.Description,
                Icon: "sparkles",
                Category: "Skills",
                ScreenAppKeys: screenAppKeys ?? [],
                RequiredContracts: requiredContracts ?? [],
                Sha256: string.Empty,
                ScriptCount: 1,
                FeatureCount: string.IsNullOrWhiteSpace(featureText) ? 0 : 1,
                OwnerRuleCount: 0),
            [new ExperienceBehaviorScript(skillId, csharpSource)],
            string.IsNullOrWhiteSpace(featureText) ? [] : [new ExperienceFeatureFile("scenario.feature", featureText)],
            []).WithComputedDigest();
        return new AuthoredCapability(
            AuthoredCapabilityKind.Experience,
            id,
            null,
            manifest.Title,
            manifest,
            bundle,
            experience);
    }
}
