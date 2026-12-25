using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("apps.public-profile-metadata")]
public sealed record PublicProfileMetadata(
    [property: Id(0)] string Handle,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string Bio,
    [property: Id(4)] string AvatarUrl,
    [property: Id(5)] SoftwareSkillManifest[] PublishedSkills);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SoftwareBehaviorScript))]
[JsonSerializable(typeof(SoftwareFeatureFile))]
[JsonSerializable(typeof(SoftwareOwnerRule))]
[JsonSerializable(typeof(PublicProfileMetadata))]
[JsonSerializable(typeof(PublicProfileMetadata[]))]
[JsonSerializable(typeof(GiExportedZettel))]
[JsonSerializable(typeof(GiExportedRuleBinding))]
[JsonSerializable(typeof(GiExportedRule))]
[JsonSerializable(typeof(GiExportedExpertisePack))]
[JsonSerializable(typeof(PortableKnowledgeGraph))]
[JsonSerializable(typeof(SharedNeuronBinding))]
[JsonSerializable(typeof(WeightedKnowledgeSynapse))]
[JsonSerializable(typeof(CombinatorialRecipe))]
[JsonSerializable(typeof(PortableKnowledgeScript))]
[JsonSerializable(typeof(MarketplaceListing))]
[JsonSerializable(typeof(MarketplaceListing[]))]
[JsonSerializable(typeof(SoftwareScreenSpec))]
[JsonSerializable(typeof(AppPackage))]
[JsonSerializable(typeof(SoftwareAppPackage))]
[JsonSerializable(typeof(CompiledHeadBlobRef))]
[JsonSerializable(typeof(CompiledHeadBlobRef[]))]
[JsonSerializable(typeof(EvalCertificate))]
[JsonSerializable(typeof(SoftwareSkillManifest))]
[JsonSerializable(typeof(SoftwareSkillManifest[]))]
[JsonSerializable(typeof(SkillWeightBlob))]
[JsonSerializable(typeof(SkillWeightBlob[]))]
[JsonSerializable(typeof(SoftwareSkillPackage))]
[JsonSerializable(typeof(SkillSharePayload))]
[JsonSerializable(typeof(SkillSafetyScanReport))]
[JsonSerializable(typeof(SkillMasteryReport))]
[JsonSerializable(typeof(VibeComposeRequest))]
[JsonSerializable(typeof(VibeComposeResult))]
[JsonSerializable(typeof(VibeActionResult))]
[JsonSerializable(typeof(VibePinnedApp))]
public sealed partial class MarketplaceContractsJson : JsonSerializerContext;
