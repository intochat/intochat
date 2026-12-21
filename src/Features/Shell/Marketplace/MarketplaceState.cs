using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.Mesh;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Marketplace;

public sealed record MarketplaceNavArgs(
    string? ExperienceId = null,
    string? Publisher = null,
    string? App = null,
    string? Sha256 = null,
    string? Category = null,
    string? Query = null,
    string? Tab = null,
    string? Route = null,
    string? SkillId = null);

public sealed record MarketplaceConsentSheet(
    string Kind,
    string TargetId,
    string Title,
    string Publisher,
    string Version,
    string ApprovedToken,
    string[] RequiredRights,
    string[] ScriptIds,
    string[] ScreenKeys,
    int OwnerRuleCount,
    bool IsUpdate = false);

public sealed record MarketplaceAppState(
    string Tab = "apps",
    string Category = "all",
    string SearchQuery = "",
    string? SelectedKind = null,
    string? SelectedId = null,
    ExperienceManifest[]? Experiences = null,
    InstalledExperienceRecord[]? InstalledExperiences = null,
    ExperienceBundle? SelectedExperience = null,
    GalleryEntry[]? Apps = null,
    AppDetail? SelectedApp = null,
    MarketplaceConsentSheet? ConsentSheet = null,
    string? SelectedFile = null,
    string? Status = null,
    string? Error = null,
    SkillManifest[]? Skills = null,
    SkillBundle? SelectedSkill = null,
    string[]? InstalledSkillIds = null,
    string[]? InhibitedSkillIds = null,
    string[]? BoundEntities = null,
    string[]? MissingEntities = null,
    MeshSharedSkillCard[]? SharedSkillCards = null,
    string? ShareTargetPeerId = null,
    bool ShowVerificationDrawer = false,
    string SkillFilter = "all",
    KnowledgePackManifest[]? KnowledgePacks = null,
    double[]? KnowledgePackTrustScores = null,
    KnowledgePackManifest? SelectedKnowledgePack = null,
    string[]? InstalledKnowledgePackCids = null)
{
    public MarketplaceAppState() : this(Tab: "apps") { }
}

[Signal("marketplace.open")] public sealed record MarketplaceOpen(string? Input = null, string? View = null, string? Section = null) : Signal;
[Signal("marketplace.refresh")] public sealed record MarketplaceRefresh : Signal;
[Signal("marketplace.search")] public sealed record MarketplaceSearch(string? Value = null) : Signal;
[Signal("marketplace.set-tab")] public sealed record MarketplaceSetTab(string? Tab = null, string? Id = null) : Signal;
[Signal("marketplace.set-category")] public sealed record MarketplaceSetCategory(string? Category = null) : Signal;
[Signal("marketplace.set-skill-filter")] public sealed record MarketplaceSetSkillFilter(string? Filter = null) : Signal;
[Signal("marketplace.select-item")] public sealed record MarketplaceSelectCatalogItem(string? Id = null) : Signal;
[Signal("marketplace.select-skill")] public sealed record MarketplaceSelectSkill(string? SkillId = null) : Signal;
[Signal("marketplace.select-experience")] public sealed record MarketplaceSelectExperience(string? ExperienceId = null) : Signal;
[Signal("marketplace.select-file")] public sealed record MarketplaceSelectFile(string? Path = null, string? Id = null) : Signal;
[Signal("marketplace.select-app")] public sealed record MarketplaceSelectApp(string? Publisher = null, string? Name = null) : Signal;
[Signal("marketplace.open-experience-consent")] public sealed record MarketplaceOpenExperienceConsent(string? ExperienceId = null, string? ExpectedSha256 = null) : Signal;
[Signal("marketplace.confirm-install-experience")] public sealed record MarketplaceConfirmInstallExperience(string? ExperienceId = null, string? ApprovedSha256 = null) : Signal;
[Signal("marketplace.uninstall-experience")] public sealed record MarketplaceUninstallExperience(string? ExperienceId = null) : Signal;
[Signal("marketplace.install-skill")] public sealed record MarketplaceInstallSkill(string? SkillId = null, string? ApprovedSha256 = null) : Signal;
[Signal("marketplace.inhibit-skill")] public sealed record MarketplaceInhibitSkill(string? SkillId = null) : Signal;
[Signal("marketplace.uninstall-skill")] public sealed record MarketplaceUninstallSkill(string? SkillId = null) : Signal;
[Signal("marketplace.publish-skill")] public sealed record MarketplacePublishSkill(string? SkillId = null, string? Version = null) : Signal;
[Signal("marketplace.share-skill")] public sealed record MarketplaceShareSkill(string? SkillId = null, string? PeerId = null) : Signal;
[Signal("marketplace.install-knowledge-pack")] public sealed record MarketplaceInstallKnowledgePack(string? PackCid = null) : Signal;
[Signal("marketplace.uninstall-knowledge-pack")] public sealed record MarketplaceUninstallKnowledgePack(string? PackCid = null) : Signal;
[Signal("marketplace.install-app")] public sealed record MarketplaceInstallApp(string? Publisher = null, string? Name = null, string? ConsentDigest = null) : Signal;
[Signal("marketplace.update-app")] public sealed record MarketplaceUpdateApp(string? InstalledName = null, string? ConsentDigest = null) : Signal;
[Signal("marketplace.uninstall-app")] public sealed record MarketplaceUninstallApp(string? InstalledName = null) : Signal;
[Signal("marketplace.close-consent")] public sealed record MarketplaceCloseConsent : Signal;
[Signal("marketplace.toggle-verification-drawer")] public sealed record MarketplaceToggleVerificationDrawer : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MarketplaceNavArgs))]
[JsonSerializable(typeof(MarketplaceConsentSheet))]
[JsonSerializable(typeof(MarketplaceAppState))]
[JsonSerializable(typeof(KnowledgePackManifest))]
[JsonSerializable(typeof(KnowledgePackManifest[]))]
[JsonSerializable(typeof(SkillSharePayload))]
[JsonSerializable(typeof(MeshSharedSkillCard))]
[JsonSerializable(typeof(MeshSharedSkillCard[]))]
[JsonSerializable(typeof(MarketplaceOpen))]
[JsonSerializable(typeof(MarketplaceRefresh))]
[JsonSerializable(typeof(MarketplaceSearch))]
[JsonSerializable(typeof(MarketplaceSetTab))]
[JsonSerializable(typeof(MarketplaceSetCategory))]
[JsonSerializable(typeof(MarketplaceSetSkillFilter))]
[JsonSerializable(typeof(MarketplaceSelectCatalogItem))]
[JsonSerializable(typeof(MarketplaceSelectSkill))]
[JsonSerializable(typeof(MarketplaceSelectExperience))]
[JsonSerializable(typeof(MarketplaceSelectFile))]
[JsonSerializable(typeof(MarketplaceSelectApp))]
[JsonSerializable(typeof(MarketplaceOpenExperienceConsent))]
[JsonSerializable(typeof(MarketplaceConfirmInstallExperience))]
[JsonSerializable(typeof(MarketplaceUninstallExperience))]
[JsonSerializable(typeof(MarketplaceInstallSkill))]
[JsonSerializable(typeof(MarketplaceInhibitSkill))]
[JsonSerializable(typeof(MarketplaceUninstallSkill))]
[JsonSerializable(typeof(MarketplacePublishSkill))]
[JsonSerializable(typeof(MarketplaceShareSkill))]
[JsonSerializable(typeof(MarketplaceInstallKnowledgePack))]
[JsonSerializable(typeof(MarketplaceUninstallKnowledgePack))]
[JsonSerializable(typeof(MarketplaceInstallApp))]
[JsonSerializable(typeof(MarketplaceUpdateApp))]
[JsonSerializable(typeof(MarketplaceUninstallApp))]
[JsonSerializable(typeof(MarketplaceCloseConsent))]
[JsonSerializable(typeof(MarketplaceToggleVerificationDrawer))]
internal sealed partial class MarketplaceAppJsonContext : JsonSerializerContext;
