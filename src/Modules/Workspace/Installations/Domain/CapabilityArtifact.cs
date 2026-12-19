namespace IntoChat.OS.Modules.Apps.Installations;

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
            throw new InvalidDataException($"Skill bundle '{bundle.Manifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({bundle.Manifest.TotalSizeBytes} bytes).");
        }
        var serializedBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        if (serializedBytes.Length > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"Serialized skill bundle '{bundle.Manifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({serializedBytes.Length} bytes).");
        }
        var requirements = CapabilityRequirements.Of(null, bundle.Manifest.RequiredEntityContracts, bundle.Manifest.ScreenAppKeys);
        return new(CapabilityRef.Parse(bundle.Manifest.SkillId), CapabilityKind.Skill, bundle.Manifest.Version, digest, casHash,
            bundle.Manifest.Title, bundle.Manifest.Summary, bundle.Manifest.Icon, bundle.Manifest.Category ?? "Skill",
            requirements, SkillManifest: bundle.Manifest);
    }

    public static CapabilityArtifact OfExperience(ExperienceBundle bundle, string casHash, string digest)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        var requirements = CapabilityRequirements.Of(null, bundle.Manifest.RequiredContracts, bundle.Manifest.ScreenAppKeys);
        return new(CapabilityRef.Parse(bundle.Manifest.ExperienceId), CapabilityKind.Experience, bundle.Manifest.Version, digest, casHash,
            bundle.Manifest.Title, bundle.Manifest.Summary, bundle.Manifest.Icon, bundle.Manifest.Category ?? string.Empty,
            requirements, ExperienceManifest: bundle.Manifest);
    }

    public static CapabilityArtifact OfApp(CapabilityRef id, AppBundle bundle, string casHash, string digest, AppSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return new(id, CapabilityKind.App, bundle.Version, digest, casHash, bundle.Manifest.Title, bundle.Manifest.Description,
            bundle.Manifest.Icon, bundle.Manifest.Category ?? string.Empty, CapabilityRequirements.Of(bundle.Manifest), source, bundle.Manifest);
    }
}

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
        => this with { CasHash = casHash, Version = version, Digest = digest, Requirements = requirements, Consent = requirements.Digest() };
}
