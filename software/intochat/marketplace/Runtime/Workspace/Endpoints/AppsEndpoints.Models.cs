using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;

internal sealed record PackageCompileResponse(
    bool Succeeded,
    IReadOnlyList<string> Errors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AppPackage? Package);

internal sealed record AppCatalogOriginResponse(string Publisher, string Name, string Version);

internal sealed record AppCatalogItemResponse(
    string Name,
    string Title,
    string Description,
    string Status,
    string Version,
    string[] Operations,
    string? Icon,
    string? PublishedVersion,
    AppCatalogOriginResponse? Origin,
    bool Edited,
    bool UpdateAvailable,
    bool ShippedUpdate);

internal sealed record AppViewResponse(
    string Name,
    SoftwareScreenSpec Manifest,
    string Spec,
    Dictionary<string, string> Files,
    Dictionary<string, string> Settings,
    Dictionary<string, string> Connections,
    string Version,
    string Status,
    string[] Activity,
    AppVersionSummary[] Versions,
    string? PublishedVersion,
    AppOrigin? Origin,
    bool Edited,
    View? View,
    View? Side,
    long ViewRevision);

internal sealed record AppDeletedResponse(string Deleted);

internal sealed record AppRequestAcceptedResponse(string RequestId);

internal sealed record AppImportConsentResponse(string Status, AppRequirements? Requires, string Consent, string? Error);

internal sealed record AppInstallOkResponse(string Status, string? InstalledName);

internal sealed record AppInstallConsentResponse(string Status, AppRequirements? Requires, string? Error);

internal sealed record AppUpdateConsentResponse(string Status, AppRequirements? Added, AppRequirements? Requires, string? Error);

internal sealed record AppInstallRefusedResponse(string Status, string? Error);
