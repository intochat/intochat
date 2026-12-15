using System.Text.Json.Serialization;
using IntoChat.SystemLifecycle;

namespace IntoChat.OS.Release.Distribution;

internal sealed record SovereignOsCycloneDxDocument(
    [property: JsonPropertyName("bomFormat")] string BomFormat,
    [property: JsonPropertyName("specVersion")] string SpecVersion,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("metadata")] SovereignOsCycloneDxMetadata Metadata,
    [property: JsonPropertyName("components")] SovereignOsCycloneDxComponent[] Components);

internal sealed record SovereignOsCycloneDxMetadata(
    [property: JsonPropertyName("component")] SovereignOsCycloneDxComponent Component);

internal sealed record SovereignOsCycloneDxComponent(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("description"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

internal sealed record SovereignOsSlsaStatement(
    [property: JsonPropertyName("_type")] string Type,
    [property: JsonPropertyName("subject")] SovereignOsSlsaSubject[] Subject,
    [property: JsonPropertyName("predicateType")] string PredicateType,
    [property: JsonPropertyName("predicate")] SovereignOsSlsaPredicate Predicate);

internal sealed record SovereignOsSlsaSubject(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("digest")] SovereignOsSlsaDigest Digest);

internal sealed record SovereignOsSlsaDigest(
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("dmVerityRoot")] string DmVerityRoot);

internal sealed record SovereignOsSlsaPredicate(
    [property: JsonPropertyName("buildDefinition")] SovereignOsSlsaBuildDefinition BuildDefinition);

internal sealed record SovereignOsSlsaBuildDefinition(
    [property: JsonPropertyName("buildType")] string BuildType,
    [property: JsonPropertyName("externalParameters")] SovereignOsSlsaExternalParameters ExternalParameters);

internal sealed record SovereignOsSlsaExternalParameters(
    [property: JsonPropertyName("architecture")] string Architecture,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sourceDateEpoch")] long SourceDateEpoch);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SignedOsReleaseManifest))]
[JsonSerializable(typeof(SovereignOsCycloneDxDocument))]
[JsonSerializable(typeof(SovereignOsSlsaStatement))]
[JsonSerializable(typeof(IntoChat.OS.Release.Virtualization.SovereignBootAssertionReport))]
internal sealed partial class SovereignOsArtifactsJson : JsonSerializerContext;
