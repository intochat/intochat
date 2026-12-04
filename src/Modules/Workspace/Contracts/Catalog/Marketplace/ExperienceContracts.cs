using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

/// <summary>One C# behavior script included in a portable <see cref="ExperienceBundle"/>.</summary>
[GenerateSerializer, Alias("apps.experience-behavior-script")]
public sealed record ExperienceBehaviorScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Source,
    [property: Id(2)] string? Sha256 = null);

/// <summary>One English BDD <c>.feature</c> specification file included in an <see cref="ExperienceBundle"/>.</summary>
[GenerateSerializer, Alias("apps.experience-feature-file")]
public sealed record ExperienceFeatureFile(
    [property: Id(0)] string Path,
    [property: Id(1)] string Content);

/// <summary>One owner rule seeded into <c>IMemory</c> under <c>scope: "experience:{experienceId}"</c> when installed.</summary>
[GenerateSerializer, Alias("apps.experience-owner-rule")]
public sealed record ExperienceOwnerRule(
    [property: Id(0)] string Subject,
    [property: Id(1)] string RuleText,
    [property: Id(2)] int Importance = 9);

/// <summary>Publicly inspectable manifest describing a published Experience in the Marketplace.</summary>
[GenerateSerializer, Alias("apps.experience-manifest")]
public sealed record ExperienceManifest(
    [property: Id(0)] string ExperienceId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Version,
    [property: Id(3)] string Title,
    [property: Id(4)] string Summary,
    [property: Id(5)] string Icon,
    [property: Id(6)] string Category,
    [property: Id(7)] string[] ScreenAppKeys,
    [property: Id(8)] string[] RequiredContracts,
    [property: Id(9)] string Sha256,
    [property: Id(10)] int ScriptCount,
    [property: Id(11)] int FeatureCount,
    [property: Id(12)] int OwnerRuleCount,
    [property: Id(13)] bool IsPublic = true,
    [property: Id(14)] DateTimeOffset? PublishedAt = null);

/// <summary>Self-contained, cross-brain-safe Experience share payload embedded directly in DM message metadata.</summary>
[GenerateSerializer, Alias("apps.experience-share-payload")]
public sealed record ExperienceSharePayload(
    [property: Id(0)] string ExperienceId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Version,
    [property: Id(5)] string Icon,
    [property: Id(6)] int ScriptCount,
    [property: Id(7)] int ScreenCount,
    [property: Id(8)] string[] RequiredContracts,
    [property: Id(9)] string Sha256);

/// <summary>Complete SHA-256-locked Experience bundle including behavior scripts, screen keys, BDD features, and owner rules.</summary>
[GenerateSerializer, Alias("apps.experience-bundle")]
public sealed record ExperienceBundle(
    [property: Id(0)] ExperienceManifest Manifest,
    [property: Id(1)] ExperienceBehaviorScript[] Scripts,
    [property: Id(2)] ExperienceFeatureFile[] FeatureFiles,
    [property: Id(3)] ExperienceOwnerRule[] OwnerRules)
{
    [JsonIgnore]
    public string[] ScreenAppKeys => Manifest.ScreenAppKeys;

    [JsonIgnore]
    public string[] RequiredContracts => Manifest.RequiredContracts;

    [JsonIgnore]
    public string Sha256 => Manifest.Sha256;
    public static string NormalizeId(string publisher, string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        return $"{publisher.Trim().ToLowerInvariant()}/{slug.Trim().ToLowerInvariant()}";
    }

    public static string ComputeSha256(
        string experienceId,
        string publisher,
        string version,
        string title,
        string summary,
        string icon,
        string category,
        ExperienceBehaviorScript[]? scripts,
        string[]? screenAppKeys,
        ExperienceFeatureFile[]? featureFiles,
        string[]? requiredContracts,
        ExperienceOwnerRule[]? ownerRules)
    {
        var sb = new StringBuilder(512);
        sb.Append("exp-v1|")
            .Append(experienceId).Append('|')
            .Append(publisher).Append('|')
            .Append(version).Append('|')
            .Append(title).Append('|')
            .Append(summary).Append('|')
            .Append(icon).Append('|')
            .Append(category);

        foreach (var script in (scripts ?? []).OrderBy(static s => s.ScriptId, StringComparer.Ordinal))
        {
            sb.Append("|script:").Append(script.ScriptId).Append(':').Append(script.Source);
        }

        foreach (var key in (screenAppKeys ?? []).OrderBy(static k => k, StringComparer.Ordinal))
        {
            sb.Append("|screen:").Append(key);
        }

        foreach (var feature in (featureFiles ?? []).OrderBy(static f => f.Path, StringComparer.Ordinal))
        {
            sb.Append("|feature:").Append(feature.Path).Append(':').Append(feature.Content);
        }

        foreach (var contract in (requiredContracts ?? []).OrderBy(static c => c, StringComparer.Ordinal))
        {
            sb.Append("|contract:").Append(contract);
        }

        foreach (var rule in (ownerRules ?? [])
            .OrderBy(static r => r.Subject, StringComparer.Ordinal)
            .ThenBy(static r => r.RuleText, StringComparer.Ordinal))
        {
            sb.Append("|rule:").Append(rule.Subject).Append(':').Append(rule.RuleText).Append(':').Append(rule.Importance);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public string ComputeSha256() => ComputeSha256(
        Manifest.ExperienceId,
        Manifest.Publisher,
        Manifest.Version,
        Manifest.Title,
        Manifest.Summary,
        Manifest.Icon,
        Manifest.Category,
        Scripts,
        ScreenAppKeys,
        FeatureFiles,
        RequiredContracts,
        OwnerRules);

    public ExperienceBundle WithComputedDigest()
    {
        var scripts = (Scripts ?? []).Select(static s => s with
        {
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.Source ?? string.Empty))),
        }).ToArray();
        var screens = ScreenAppKeys ?? [];
        var features = FeatureFiles ?? [];
        var contracts = RequiredContracts ?? [];
        var rules = OwnerRules ?? [];

        var digest = ComputeSha256(
            Manifest.ExperienceId,
            Manifest.Publisher,
            Manifest.Version,
            Manifest.Title,
            Manifest.Summary,
            Manifest.Icon,
            Manifest.Category,
            scripts,
            screens,
            features,
            contracts,
            rules);

        var nextManifest = Manifest with
        {
            ScreenAppKeys = screens,
            RequiredContracts = contracts,
            Sha256 = digest,
            ScriptCount = scripts.Length,
            FeatureCount = features.Length,
            OwnerRuleCount = rules.Length,
        };

        return new ExperienceBundle(nextManifest, scripts, features, rules);
    }

    public ExperienceSharePayload ToSharePayload() => new(
        Manifest.ExperienceId,
        Manifest.Publisher,
        Manifest.Title,
        Manifest.Summary,
        Manifest.Version,
        Manifest.Icon,
        Scripts.Length,
        ScreenAppKeys.Length,
        RequiredContracts,
        Sha256);
}

/// <summary>Result of installing an <see cref="ExperienceBundle"/> into a brain.</summary>
[GenerateSerializer, Alias("apps.experience-install-outcome")]
public sealed record ExperienceInstallOutcome(
    [property: Id(0)] bool Ok,
    [property: Id(1)] string ExperienceId,
    [property: Id(2)] string? InstalledSha256,
    [property: Id(3)] string? Message = null,
    [property: Id(4)] AppInstallStatus Status = AppInstallStatus.Ok,
    [property: Id(5)] string[]? MountedScripts = null,
    [property: Id(6)] string[]? ActivatedScreens = null,
    [property: Id(7)] string[]? SeededRuleIds = null,
    [property: Id(8)] string[]? RequiredContracts = null)
{
    public static ExperienceInstallOutcome Installed(
        string experienceId,
        string sha256,
        string[] mountedScripts,
        string[] activatedScreens,
        string[] seededRuleIds) => new(
            Ok: true,
            ExperienceId: experienceId,
            InstalledSha256: sha256,
            Message: null,
            Status: AppInstallStatus.Ok,
            MountedScripts: mountedScripts,
            ActivatedScreens: activatedScreens,
            SeededRuleIds: seededRuleIds);

    public static ExperienceInstallOutcome NeedsConsent(
        string experienceId,
        string sha256,
        string[] requiredContracts,
        string? message = null) => new(
            Ok: false,
            ExperienceId: experienceId,
            InstalledSha256: sha256,
            Message: message ?? "Review the Experience SHA-256 digest and required Twin rights before installing.",
            Status: AppInstallStatus.NeedsConsent,
            RequiredContracts: requiredContracts);

    public static ExperienceInstallOutcome Refused(string experienceId, string message) => new(
        Ok: false,
        ExperienceId: experienceId,
        InstalledSha256: null,
        Message: message,
        Status: AppInstallStatus.Refused);
}

/// <summary>Installed Experience state tracked per brain for update detection and 1-click uninstall.</summary>
[GenerateSerializer, Alias("apps.installed-experience")]
public sealed record InstalledExperienceRecord(
    [property: Id(0)] string ExperienceId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Version,
    [property: Id(3)] string Title,
    [property: Id(4)] string Sha256,
    [property: Id(5)] string[] MountedScripts,
    [property: Id(6)] string[] ActivatedScreens,
    [property: Id(7)] string[] SeededRuleIds,
    [property: Id(8)] DateTimeOffset InstalledAt)
{
    public AppManifest ToAppManifest()
        => new(Title, $"Installed v{Version}", [], [], [], Category: "Experience");
}

/// <summary>Public profile metadata served anonymously on <c>GET /@{handle}</c> without touching private brain state.</summary>
[GenerateSerializer, Alias("apps.public-profile-metadata")]
public sealed record PublicProfileMetadata(
    [property: Id(0)] string Handle,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string Bio,
    [property: Id(4)] string AvatarUrl,
    [property: Id(5)] ExperienceManifest[] PublishedExperiences);

/// <summary>DI registration for a first-party shipped <see cref="ExperienceBundle"/> seeded into the Marketplace.</summary>
public sealed record ShippedExperienceRegistration(ExperienceBundle Bundle);

/// <summary>Published by <see cref="IExperienceStore"/> whenever Experiences are installed or uninstalled in a brain.</summary>
[DigitalBrain.Signal("apps.experiences-changed")]
public sealed record ExperiencesChanged(int InstalledCount) : DigitalBrain.Signal;

/// <summary>Per-brain durable store for installed <see cref="ExperienceBundle"/> entries.</summary>
[NeuronAlias("apps.experiences"), DefaultNeuronType("apps.experiences"), DefaultNeuronKey(DefaultKey)]
public interface IExperienceStore
{
    const string DefaultKey = "apps/experiences";

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<InstalledExperienceRecord[]> ListInstalled();

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<InstalledExperienceRecord?> ReadInstalled(string experienceId);

    [PersonOnly("Installing an Experience requires a signed-in person.")]
    Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256);

    [PersonOnly("Installing an Experience requires a signed-in person.")]
    Task<ExperienceInstallOutcome> InstallBundle(ExperienceBundle bundle, string approvedSha256);

    [PersonOnly("Uninstalling an Experience requires a signed-in person.")]
    Task<bool> UninstallExperience(string experienceId);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ExperienceBehaviorScript))]
[JsonSerializable(typeof(ExperienceFeatureFile))]
[JsonSerializable(typeof(ExperienceOwnerRule))]
[JsonSerializable(typeof(ExperienceManifest))]
[JsonSerializable(typeof(ExperienceManifest[]))]
[JsonSerializable(typeof(ExperienceSharePayload))]
[JsonSerializable(typeof(ExperienceBundle))]
[JsonSerializable(typeof(ExperienceBundle[]))]
[JsonSerializable(typeof(ExperienceInstallOutcome))]
[JsonSerializable(typeof(InstalledExperienceRecord))]
[JsonSerializable(typeof(InstalledExperienceRecord[]))]
[JsonSerializable(typeof(ExperiencesChanged))]
[JsonSerializable(typeof(PublicProfileMetadata))]
[JsonSerializable(typeof(PublicProfileMetadata[]))]
public sealed partial class MarketplaceContractsJson : JsonSerializerContext;
