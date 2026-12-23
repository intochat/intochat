using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.Apps;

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

[GenerateSerializer, Alias("apps.public-profile-metadata")]
public sealed record PublicProfileMetadata(
    [property: Id(0)] string Handle,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string Bio,
    [property: Id(4)] string AvatarUrl,
    [property: Id(5)] ExperienceManifest[] PublishedExperiences);

[IntoChat.Signal("apps.experiences-changed")]
public sealed record ExperiencesChanged(int InstalledCount) : DigitalBrain.Signal;

[NeuronAlias("apps.experiences"), DefaultNeuronType("apps.experiences"), DefaultNeuronKey(DefaultKey)]
public interface IExperienceStore
{
    const string DefaultKey = "apps/experiences";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<InstalledExperienceRecord[]> ListInstalled();

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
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
[JsonSerializable(typeof(AppManifest))]
[JsonSerializable(typeof(AppPackage))]
[JsonSerializable(typeof(AppBundle))]
[JsonSerializable(typeof(CompiledHeadBlobRef))]
[JsonSerializable(typeof(CompiledHeadBlobRef[]))]
[JsonSerializable(typeof(EvalCertificate))]
[JsonSerializable(typeof(SkillManifest))]
[JsonSerializable(typeof(SkillManifest[]))]
[JsonSerializable(typeof(SkillWeightBlob))]
[JsonSerializable(typeof(SkillWeightBlob[]))]
[JsonSerializable(typeof(SkillBundle))]
[JsonSerializable(typeof(SkillSharePayload))]
[JsonSerializable(typeof(SkillSafetyScanReport))]
[JsonSerializable(typeof(SkillPackResult))]
[JsonSerializable(typeof(SkillMasteryReport))]
public sealed partial class MarketplaceContractsJson : JsonSerializerContext;
