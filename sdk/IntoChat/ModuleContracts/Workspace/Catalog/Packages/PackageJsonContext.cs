using System.Text.Json.Serialization;
using IntoChat.Modules.Apps.Tools;

namespace IntoChat.Modules.Apps.Packages;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(PackageKind))]
[JsonSerializable(typeof(PackageSettingType))]
[JsonSerializable(typeof(PackageSettingScope))]
[JsonSerializable(typeof(PackageManifest))]
[JsonSerializable(typeof(PackagePublisher))]
[JsonSerializable(typeof(PackageCompatibility))]
[JsonSerializable(typeof(PackageRequirements))]
[JsonSerializable(typeof(PackageConnectionRequirement))]
[JsonSerializable(typeof(PackageSandboxRequirement))]
[JsonSerializable(typeof(PackageContents))]
[JsonSerializable(typeof(PackageSettingSchema))]
[JsonSerializable(typeof(PackageSettingEntry))]
[JsonSerializable(typeof(PackageCatalogEntry))]
[JsonSerializable(typeof(PackageCatalogPage))]
[JsonSerializable(typeof(PackageVersionIndex))]
[JsonSerializable(typeof(KnowledgeBundleManifest))]
[JsonSerializable(typeof(KnowledgeBundleChunk))]
[JsonSerializable(typeof(KnowledgeBundleChunk[]))]
[JsonSerializable(typeof(KnowledgeBundleInstallResult))]
[JsonSerializable(typeof(KnowledgeBundleUninstallResult))]
[JsonSerializable(typeof(IntoChat.Modules.AI.Resonance.PortableKnowledgeGraph))]
[JsonSerializable(typeof(AppToolMetadata))]
[JsonSerializable(typeof(AppToolInvocationRequest))]
[JsonSerializable(typeof(AppToolInvocationResult))]
public sealed partial class PackageJsonContext : JsonSerializerContext;
