using System.Text.Json.Serialization;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;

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
[JsonSerializable(typeof(Dictionary<string, bool>), TypeInfoPropertyName = "DictionaryStringBoolean")]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

internal static class WorkspaceAppsJsonContext
{
    public static WorkspaceJsonContext Default => WorkspaceJsonContext.Default;
}
