using System.Text.Json.Serialization;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Internal;
using IntoChat.Software.UI.Contracts;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Software.UI.Internal.Shell.Shared;
using IntoChat.Software.UI.Internal.Shell.Workspace;

namespace IntoChat.Software.UI.Internal.Shell;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    MaxDepth = 128)]
[JsonSerializable(typeof(ConnectResponse))]
[JsonSerializable(typeof(ActDeliveredResponse))]
[JsonSerializable(typeof(SpecialistOpenPayload))]
[JsonSerializable(typeof(UiErrorResponse))]
[JsonSerializable(typeof(UnitViewportResponse))]
[JsonSerializable(typeof(EmptyViewportResponse))]
[JsonSerializable(typeof(TargetedViewportResponse))]
[JsonSerializable(typeof(ActRequest))]
[JsonSerializable(typeof(RequestBody))]
[JsonSerializable(typeof(UiRequestAcceptedResponse))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(DesktopShellProjection))]
[JsonSerializable(typeof(CompanionConfig))]
[JsonSerializable(typeof(CompanionChanged))]
[JsonSerializable(typeof(PreferencesUpdatedEvent))]
[JsonSerializable(typeof(CompanionMascotRequest))]
[JsonSerializable(typeof(CompanionEnabledRequest))]
[JsonSerializable(typeof(EnclaveAttestationProofWire))]
[JsonSerializable(typeof(ComputeSummaryResponse))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(View))]
[JsonSerializable(typeof(WindowOpenRequested))]
[JsonSerializable(typeof(FilesSelected))]
[JsonSerializable(typeof(SaveTargetSelected))]
[JsonSerializable(typeof(FileSelectionCancelled))]
[JsonSerializable(typeof(RequestNativeFileDialog))]
[JsonSerializable(typeof(WebBrowserView))]
[JsonSerializable(typeof(WorkspaceCommandRequest))]
[JsonSerializable(typeof(WorkspaceState))]
[JsonSerializable(typeof(WorkspaceConflictResponse))]
[JsonSerializable(typeof(ConfirmationEndpoints.ConfirmationAnswer))]
[JsonSerializable(typeof(DeliveredResponse))]
[JsonSerializable(typeof(WorkspaceEndpoints.NavigationCommand))]
[JsonSerializable(typeof(WorkspaceEndpoints.NeuronCommand))]
internal sealed partial class UiShellJsonContext : JsonSerializerContext;
