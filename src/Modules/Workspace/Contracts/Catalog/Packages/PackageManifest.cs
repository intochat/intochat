using System.Text.Json.Serialization;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Packages;

[JsonConverter(typeof(JsonStringEnumConverter<PackageKind>))]
[GenerateSerializer, Alias("apps.package-kind")]
public enum PackageKind
{
    [JsonStringEnumMemberName("skill-set")]
    SkillSet = 0,

    [JsonStringEnumMemberName("knowledge-bundle")]
    KnowledgeBundle = 1,

    [JsonStringEnumMemberName("agent-app")]
    AgentApp = 2,

    [JsonStringEnumMemberName("sandbox-tool")]
    SandboxTool = 3,

    [JsonStringEnumMemberName("composite")]
    Composite = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter<PackageSettingType>))]
[GenerateSerializer, Alias("apps.package-setting-type")]
public enum PackageSettingType
{
    [JsonStringEnumMemberName("boolean")]
    Boolean = 0,

    [JsonStringEnumMemberName("integer")]
    Integer = 1,

    [JsonStringEnumMemberName("string")]
    String = 2,

    [JsonStringEnumMemberName("enum")]
    Enum = 3,

    [JsonStringEnumMemberName("secretRef")]
    SecretRef = 4,

    [JsonStringEnumMemberName("connectionSlot")]
    ConnectionSlot = 5,
}

[JsonConverter(typeof(JsonStringEnumConverter<PackageSettingScope>))]
[GenerateSerializer, Alias("apps.package-setting-scope")]
public enum PackageSettingScope
{
    [JsonStringEnumMemberName("brain")]
    Brain = 0,

    [JsonStringEnumMemberName("device")]
    Device = 1,

    [JsonStringEnumMemberName("secret")]
    Secret = 2,
}

[GenerateSerializer, Alias("apps.package-manifest")]
public sealed record PackageManifest(
    [property: Id(0), JsonPropertyName("schemaVersion")] string SchemaVersion,
    [property: Id(1), JsonPropertyName("id")] string Id,
    [property: Id(2), JsonPropertyName("kind")] PackageKind Kind,
    [property: Id(3), JsonPropertyName("version")] string Version,
    [property: Id(4), JsonPropertyName("publisher")] PackagePublisher Publisher,
    [property: Id(5), JsonPropertyName("compatibility")] PackageCompatibility? Compatibility = null,
    [property: Id(6), JsonPropertyName("requirements")] PackageRequirements? Requirements = null,
    [property: Id(7), JsonPropertyName("contents")] PackageContents? Contents = null,
    [property: Id(8), JsonPropertyName("settingsSchema")] PackageSettingSchema? SettingsSchema = null,
    [property: Id(9), JsonPropertyName("title")] string? Title = null,
    [property: Id(10), JsonPropertyName("description")] string? Description = null)
{
    public const string CurrentSchemaVersion = "1.0";
    public const string ManifestFileName = "intochat.package.json";
    public const int MaxCasPackageBytes = 20 * 1024 * 1024;
}

[GenerateSerializer, Alias("apps.package-publisher")]
public sealed record PackagePublisher(
    [property: Id(0), JsonPropertyName("account")] string Account,
    [property: Id(1), JsonPropertyName("ed25519PublicKey")] string Ed25519PublicKey,
    [property: Id(2), JsonPropertyName("signature")] string Signature);

[GenerateSerializer, Alias("apps.package-compatibility")]
public sealed record PackageCompatibility(
    [property: Id(0), JsonPropertyName("minOsVersion")] string? MinOsVersion = null,
    [property: Id(1), JsonPropertyName("platforms")] string[]? Platforms = null,
    [property: Id(2), JsonPropertyName("topology")] string[]? Topology = null);

[GenerateSerializer, Alias("apps.package-requirements")]
public sealed record PackageRequirements(
    [property: Id(0), JsonPropertyName("semanticTypes")] string[]? SemanticTypes = null,
    [property: Id(1), JsonPropertyName("connections")] PackageConnectionRequirement[]? Connections = null,
    [property: Id(2), JsonPropertyName("sandbox")] PackageSandboxRequirement? Sandbox = null,
    [property: Id(3), JsonPropertyName("consentDigest")] string? ConsentDigest = null);

[GenerateSerializer, Alias("apps.package-connection-req")]
public sealed record PackageConnectionRequirement(
    [property: Id(0), JsonPropertyName("slot")] string Slot,
    [property: Id(1), JsonPropertyName("kind")] string Kind);

[GenerateSerializer, Alias("apps.package-sandbox-req")]
public sealed record PackageSandboxRequirement(
    [property: Id(0), JsonPropertyName("allowCSharpUnit")] bool AllowCSharpUnit = false,
    [property: Id(1), JsonPropertyName("maxMemoryMb")] int MaxMemoryMb = 128,
    [property: Id(2), JsonPropertyName("network")] string Network = "none");

[GenerateSerializer, Alias("apps.package-contents")]
public sealed record PackageContents(
    [property: Id(0), JsonPropertyName("skillArchive")] string? SkillArchive = null,
    [property: Id(1), JsonPropertyName("knowledgeArchive")] string? KnowledgeArchive = null,
    [property: Id(2), JsonPropertyName("agentManifest")] string? AgentManifest = null,
    [property: Id(3), JsonPropertyName("sandboxAssembly")] string? SandboxAssembly = null,
    [property: Id(4), JsonPropertyName("bddFeatures")] string[]? BddFeatures = null);

[GenerateSerializer, Alias("apps.package-setting-schema")]
public sealed record PackageSettingSchema(
    [property: Id(0), JsonPropertyName("entries")] PackageSettingEntry[] Entries);

[GenerateSerializer, Alias("apps.package-setting-entry")]
public sealed record PackageSettingEntry(
    [property: Id(0), JsonPropertyName("key")] string Key,
    [property: Id(1), JsonPropertyName("type")] PackageSettingType Type,
    [property: Id(2), JsonPropertyName("label")] string Label,
    [property: Id(3), JsonPropertyName("defaultValue")] string? DefaultValue = null,
    [property: Id(4), JsonPropertyName("min")] int? Min = null,
    [property: Id(5), JsonPropertyName("max")] int? Max = null,
    [property: Id(6), JsonPropertyName("options")] string[]? Options = null,
    [property: Id(7), JsonPropertyName("scope")] PackageSettingScope Scope = PackageSettingScope.Brain,
    [property: Id(8), JsonPropertyName("secret")] bool Secret = false,
    [property: Id(9), JsonPropertyName("vaultScheme")] string? VaultScheme = null,
    [property: Id(10), JsonPropertyName("description")] string? Description = null);

[GenerateSerializer, Alias("apps.package-catalog-entry")]
public sealed record PackageCatalogEntry(
    [property: Id(0), JsonPropertyName("id")] string Id,
    [property: Id(1), JsonPropertyName("kind")] PackageKind Kind,
    [property: Id(2), JsonPropertyName("version")] string Version,
    [property: Id(3), JsonPropertyName("publisher")] string Publisher,
    [property: Id(4), JsonPropertyName("title")] string Title,
    [property: Id(5), JsonPropertyName("description")] string Description,
    [property: Id(6), JsonPropertyName("platforms")] string[] Platforms,
    [property: Id(7), JsonPropertyName("sha256")] string Sha256,
    [property: Id(8), JsonPropertyName("sizeBytes")] long SizeBytes,
    [property: Id(9), JsonPropertyName("publishedAtUtc")] DateTimeOffset PublishedAtUtc);

[GenerateSerializer, Alias("apps.package-catalog-page")]
public sealed record PackageCatalogPage(
    [property: Id(0), JsonPropertyName("items")] PackageCatalogEntry[] Items,
    [property: Id(1), JsonPropertyName("page")] int Page,
    [property: Id(2), JsonPropertyName("pageSize")] int PageSize,
    [property: Id(3), JsonPropertyName("totalCount")] int TotalCount);

[GenerateSerializer, Alias("apps.package-version-index")]
public sealed record PackageVersionIndex(
    [property: Id(0), JsonPropertyName("id")] string Id,
    [property: Id(1), JsonPropertyName("versions")] string[] Versions);

[GenerateSerializer, Alias("apps.kb-manifest")]
public sealed record KnowledgeBundleManifest(
    [property: Id(0), JsonPropertyName("packageId")] string PackageId,
    [property: Id(1), JsonPropertyName("version")] string Version,
    [property: Id(2), JsonPropertyName("domainPrefix")] string DomainPrefix,
    [property: Id(3), JsonPropertyName("embeddingModelId")] string? EmbeddingModelId,
    [property: Id(4), JsonPropertyName("chunkCount")] int ChunkCount,
    [property: Id(5), JsonPropertyName("contentSha256")] string ContentSha256,
    [property: Id(6), JsonPropertyName("createdAtUtc")] DateTimeOffset CreatedAtUtc)
{
    public string ProvenanceTag => $"package:{PackageId}@{Version}";
}

[GenerateSerializer, Alias("apps.kb-chunk")]
public sealed record KnowledgeBundleChunk(
    [property: Id(0), JsonPropertyName("id")] string Id,
    [property: Id(1), JsonPropertyName("title")] string Title,
    [property: Id(2), JsonPropertyName("content")] string Content,
    [property: Id(3), JsonPropertyName("contentSha256")] string ContentSha256,
    [property: Id(4), JsonPropertyName("sourcePath")] string? SourcePath = null,
    [property: Id(5), JsonPropertyName("tags")] string[]? Tags = null);

[GenerateSerializer, Alias("apps.kb-install-result")]
public sealed record KnowledgeBundleInstallResult(
    [property: Id(0), JsonPropertyName("succeeded")] bool Succeeded,
    [property: Id(1), JsonPropertyName("provenanceTag")] string ProvenanceTag,
    [property: Id(2), JsonPropertyName("ingestedChunks")] int IngestedChunks,
    [property: Id(3), JsonPropertyName("vfsPaths")] string[] VfsPaths,
    [property: Id(4), JsonPropertyName("error")] string? Error = null);

[GenerateSerializer, Alias("apps.kb-uninstall-result")]
public sealed record KnowledgeBundleUninstallResult(
    [property: Id(0), JsonPropertyName("succeeded")] bool Succeeded,
    [property: Id(1), JsonPropertyName("provenanceTag")] string ProvenanceTag,
    [property: Id(2), JsonPropertyName("removedChunks")] int RemovedChunks,
    [property: Id(3), JsonPropertyName("removedVfsPaths")] int RemovedVfsPaths,
    [property: Id(4), JsonPropertyName("error")] string? Error = null);
