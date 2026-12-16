using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Installations;

/// <summary>
/// Metadata for one installable capability. Immutable payloads (AppBundle files, ExperienceBundle scripts/rules/features,
/// skill source, package sources) live in the content-addressed store under <see cref="CasHash"/>; the artifact carries
/// only what a catalog listing or an install decision needs to see.
/// </summary>
public sealed record CapabilityArtifact(
    CapabilityRef Id,
    CapabilityKind Kind,
    string Version,
    string Digest,
    string CasHash,
    string Title,
    string Description,
    string? Icon,
    string Category,
    CapabilityRequirements Requirements,
    AppSource? Source = null,
    AppManifest? AppManifest = null,
    ExperienceManifest? ExperienceManifest = null,
    AppPackage? Package = null,
    SkillManifest? SkillManifest = null)
{
    public static CapabilityArtifact OfSkill(SkillBundle bundle, string casHash, string digest)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(casHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);

        if (bundle.Manifest.TotalSizeBytes > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException(
                $"Skill bundle '{bundle.Manifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({bundle.Manifest.TotalSizeBytes} bytes).");
        }

        var serializedBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            bundle,
            MarketplaceContractsJson.Default.SkillBundle);
        if (serializedBytes.Length > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException(
                $"Serialized skill bundle '{bundle.Manifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({serializedBytes.Length} bytes).");
        }

        var id = CapabilityRef.Parse(bundle.Manifest.SkillId);
        var requirements = CapabilityRequirements.Of(
            manifest: null,
            requiredContracts: bundle.Manifest.RequiredEntityContracts,
            screenAppKeys: bundle.Manifest.ScreenAppKeys);
        return new CapabilityArtifact(
            id,
            CapabilityKind.Skill,
            bundle.Manifest.Version,
            digest,
            casHash,
            bundle.Manifest.Title,
            bundle.Manifest.Summary,
            bundle.Manifest.Icon,
            bundle.Manifest.Category ?? "Skill",
            requirements,
            AppManifest: null,
            ExperienceManifest: null,
            Package: null,
            SkillManifest: bundle.Manifest);
    }

    public static CapabilityArtifact OfExperience(ExperienceBundle bundle, string casHash, string digest)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        var id = CapabilityRef.Parse(bundle.Manifest.ExperienceId);
        var requirements = CapabilityRequirements.Of(
            manifest: null,
            requiredContracts: bundle.Manifest.RequiredContracts,
            screenAppKeys: bundle.Manifest.ScreenAppKeys);
        return new CapabilityArtifact(
            id,
            CapabilityKind.Experience,
            bundle.Manifest.Version,
            digest,
            casHash,
            bundle.Manifest.Title,
            bundle.Manifest.Summary,
            bundle.Manifest.Icon,
            bundle.Manifest.Category ?? string.Empty,
            requirements,
            AppManifest: null,
            ExperienceManifest: bundle.Manifest);
    }

    public static CapabilityArtifact OfApp(CapabilityRef id, AppBundle bundle, string casHash, string digest, AppSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return new CapabilityArtifact(
            id,
            CapabilityKind.App,
            bundle.Version,
            digest,
            casHash,
            bundle.Manifest.Title,
            bundle.Manifest.Description,
            bundle.Manifest.Icon,
            bundle.Manifest.Category ?? string.Empty,
            CapabilityRequirements.Of(bundle.Manifest),
            source,
            bundle.Manifest);
    }
}

/// <summary>
/// One installed capability in a brain: the single durable record that replaces the parallel app origin, experience
/// record and skill registry pieces. <see cref="Consent"/> is the digest of the requirements the person accepted;
/// <see cref="Bindings"/> maps manifest slots to canonical connection keys; <see cref="Enabled"/> gates runtime activation.
/// </summary>
[GenerateSerializer, Alias("installations.record")]
public sealed record Installation(
    [property: Id(0)] CapabilityRef Id,
    [property: Id(1)] CapabilityKind Kind,
    [property: Id(2)] string Version,
    [property: Id(3)] string Digest,
    [property: Id(4)] string CasHash,
    [property: Id(5)] CapabilityRequirements Requirements,
    [property: Id(6)] StringEntry[] Bindings,
    [property: Id(7)] bool Enabled,
    [property: Id(8)] DateTimeOffset InstalledAt,
    [property: Id(9)] string? Name = null,
    [property: Id(10)] string? Title = null,
    [property: Id(11)] string? Consent = null,
    [property: Id(12)] AppSource? Source = null)
{
    public Installation WithEnabled(bool enabled) => this with { Enabled = enabled };

    public Installation WithCas(string casHash, string version, string digest, CapabilityRequirements requirements)
        => this with
        {
            CasHash = casHash,
            Version = version,
            Digest = digest,
            Requirements = requirements,
            Consent = requirements.Digest(),
        };
}
