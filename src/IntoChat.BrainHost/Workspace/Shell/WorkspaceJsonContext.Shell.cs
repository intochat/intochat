using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Units;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Apps.Social;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Flutter.Screens;
using IntoChat.Modules.Flutter.WebBrowser;
using IntoChat.Modules.Flutter.Workspace;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.Modules.Apps;

[JsonSerializable(typeof(WorkspaceErrorResponse))]
[JsonSerializable(typeof(RuleViolationResponse))]
[JsonSerializable(typeof(PackageCompileResponse))]
[JsonSerializable(typeof(AppCatalogOriginResponse))]
[JsonSerializable(typeof(AppCatalogItemResponse))]
[JsonSerializable(typeof(List<AppCatalogItemResponse>))]
[JsonSerializable(typeof(AppViewResponse))]
[JsonSerializable(typeof(AppDeletedResponse))]
[JsonSerializable(typeof(AppRequestAcceptedResponse))]
[JsonSerializable(typeof(AppImportConsentResponse))]
[JsonSerializable(typeof(AppInstallOkResponse))]
[JsonSerializable(typeof(AppInstallConsentResponse))]
[JsonSerializable(typeof(AppUpdateConsentResponse))]
[JsonSerializable(typeof(AppInstallRefusedResponse))]
[JsonSerializable(typeof(AppsEndpoints.RequestBody))]
[JsonSerializable(typeof(AppsEndpoints.RollbackRequest))]
[JsonSerializable(typeof(AppsEndpoints.SettingsRequest))]
[JsonSerializable(typeof(AppsEndpoints.SignalDispatchRequest))]
[JsonSerializable(typeof(AppsEndpoints.UpdateBody))]
[JsonSerializable(typeof(ArtCraftCatalogItemWire))]
[JsonSerializable(typeof(ArtCraftCatalogItemWire[]))]
[JsonSerializable(typeof(ArtCraftInstallResultWire))]
[JsonSerializable(typeof(StudioDocumentUpdatedWire))]
[JsonSerializable(typeof(Dictionary<string, ArtCraftRouteTargetWire>))]
[JsonSerializable(typeof(StudioRecentEntry))]
[JsonSerializable(typeof(StudioRecordRecentRequest))]
[JsonSerializable(typeof(StudioRecentsResponse))]
[JsonSerializable(typeof(StudioRecordRecentResponse))]
[JsonSerializable(typeof(PortableBrainSnapshot))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
[JsonSerializable(typeof(PostPage))]
[JsonSerializable(typeof(SocialPost))]
[JsonSerializable(typeof(SocialPost[]))]
[JsonSerializable(typeof(Dictionary<string, bool>), TypeInfoPropertyName = "DictionaryStringBoolean")]
[JsonSerializable(typeof(FriendsRecord))]
[JsonSerializable(typeof(PendingFriendCode))]
[JsonSerializable(typeof(Friend))]
[JsonSerializable(typeof(Friend[]))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(FriendsChanged))]
[JsonSerializable(typeof(FriendAdded))]
[JsonSerializable(typeof(FriendRemoved))]
[JsonSerializable(typeof(ConnectResponse))]
[JsonSerializable(typeof(ActDeliveredResponse))]
[JsonSerializable(typeof(SpecialistOpenPayload))]
[JsonSerializable(typeof(UiErrorResponse))]
[JsonSerializable(typeof(UnitViewportResponse))]
[JsonSerializable(typeof(EmptyViewportResponse))]
[JsonSerializable(typeof(TargetedViewportResponse))]
[JsonSerializable(typeof(AppUiEndpoints.ActRequest))]
[JsonSerializable(typeof(DesktopShellProjection))]
[JsonSerializable(typeof(CompanionConfig))]
[JsonSerializable(typeof(CompanionChanged))]
[JsonSerializable(typeof(CompanionMascotRequest))]
[JsonSerializable(typeof(CompanionEnabledRequest))]
[JsonSerializable(typeof(PinVaultStatusSnapshot))]
[JsonSerializable(typeof(PinVaultEntryMeta))]
[JsonSerializable(typeof(PinVaultEntryMeta[]))]
[JsonSerializable(typeof(EnclaveAttestationProofWire))]
[JsonSerializable(typeof(ComputeSummaryResponse))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(IntoChat.UI.View))]
[JsonSerializable(typeof(WebBrowserView))]
[JsonSerializable(typeof(WorkspaceCommandRequest))]
[JsonSerializable(typeof(WorkspaceState))]
[JsonSerializable(typeof(WorkspaceConflictResponse))]
[JsonSerializable(typeof(ConfirmationEndpoints.ConfirmationAnswer))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserConnect))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserDisconnect))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserUnavailable))]
[JsonSerializable(typeof(DeliveredResponse))]
[JsonSerializable(typeof(WorkspaceEndpoints.NavigationCommand))]
[JsonSerializable(typeof(WorkspaceEndpoints.NeuronCommand))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

internal static class FriendsJson
{
    public static WorkspaceJsonContext Default => WorkspaceJsonContext.Default;
}

internal static class WorkspaceAppsJsonContext
{
    public static WorkspaceJsonContext Default => WorkspaceJsonContext.Default;
}
