using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.WebBrowser;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Browser;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Workspace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace;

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
[JsonSerializable(typeof(PortableBrainSnapshot))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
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
[JsonSerializable(typeof(EnclaveAttestationProofWire))]
[JsonSerializable(typeof(ComputeSummaryResponse))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(IntoChat.Sdk.UI.View))]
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
