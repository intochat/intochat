using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Cloud.Mesh;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

[GenerateSerializer]
public sealed record MarketplaceConsentSheet(
    [property: Id(0)] string Kind,
    [property: Id(1)] string TargetId,
    [property: Id(2)] string Title,
    [property: Id(3)] string Publisher,
    [property: Id(4)] string Version,
    [property: Id(5)] string ApprovedToken,
    [property: Id(6)] string[] RequiredRights,
    [property: Id(7)] string[] ScriptIds,
    [property: Id(8)] string[] ScreenKeys,
    [property: Id(9)] int OwnerRuleCount,
    [property: Id(10)] bool IsUpdate = false);

[GenerateSerializer(IncludePrimaryConstructorParameters = false)]
public sealed record MarketplaceAppState(
    [property: Id(0)] string Tab = "apps",
    [property: Id(1)] string Category = "all",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] string? SelectedKind = null,
    [property: Id(4)] string? SelectedId = null,
    GalleryEntry[]? Apps = null,
    AppDetail? SelectedApp = null,
    [property: Id(7)] MarketplaceConsentSheet? ConsentSheet = null,
    [property: Id(8)] string? SelectedFile = null,
    [property: Id(9)] string? Status = null,
    [property: Id(10)] string? Error = null,
    [property: Id(11)] SoftwareSkillManifest[]? Skills = null,
    [property: Id(12)] SoftwareSkillPackage? SelectedSkill = null,
    [property: Id(13)] string[]? InstalledSkillIds = null,
    [property: Id(14)] string[]? InhibitedSkillIds = null,
    [property: Id(15)] string[]? BoundEntities = null,
    [property: Id(16)] string[]? MissingEntities = null,
    [property: Id(17)] string? ShareTargetPeerId = null,
    [property: Id(18)] bool ShowVerificationDrawer = false,
    [property: Id(19)] string SkillFilter = "all",
    [property: Id(20)] KnowledgePackManifest[]? KnowledgePacks = null,
    [property: Id(21)] double[]? KnowledgePackTrustScores = null,
    [property: Id(22)] KnowledgePackManifest? SelectedKnowledgePack = null,
    [property: Id(23)] string[]? InstalledKnowledgePackCids = null,
    [property: Id(24)] MarketplaceSourceDescriptor[]? Sources = null)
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
[Signal("marketplace.select-file")] public sealed record MarketplaceSelectFile(string? Path = null, string? Id = null) : Signal;
[Signal("marketplace.select-app")] public sealed record MarketplaceSelectApp(string? Publisher = null, string? Name = null) : Signal;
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
[JsonSerializable(typeof(MarketplaceConsentSheet))]
[JsonSerializable(typeof(MarketplaceAppState))]
[JsonSerializable(typeof(KnowledgePackManifest))]
[JsonSerializable(typeof(KnowledgePackManifest[]))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor[]))]
[JsonSerializable(typeof(SkillSharePayload))]
[JsonSerializable(typeof(MarketplaceOpen))]
[JsonSerializable(typeof(MarketplaceRefresh))]
[JsonSerializable(typeof(MarketplaceSearch))]
[JsonSerializable(typeof(MarketplaceSetTab))]
[JsonSerializable(typeof(MarketplaceSetCategory))]
[JsonSerializable(typeof(MarketplaceSetSkillFilter))]
[JsonSerializable(typeof(MarketplaceSelectCatalogItem))]
[JsonSerializable(typeof(MarketplaceSelectSkill))]
[JsonSerializable(typeof(MarketplaceSelectFile))]
[JsonSerializable(typeof(MarketplaceSelectApp))]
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
