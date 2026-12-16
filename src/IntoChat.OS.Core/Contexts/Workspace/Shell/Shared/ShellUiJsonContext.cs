using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Flutter.WebBrowser;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Modules.Flutter;

internal sealed record ConnectResponse(
    ViewRef? Root,
    string? ActivationApp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ShellMode = null);

internal sealed record WorkspaceCommandRequest(
    string Operation,
    string? AppId = null,
    string? WindowId = null,
    string? Target = null,
    int? TabIndex = null,
    bool? Pinned = null);

internal sealed record EnclaveAttestationProofWire(
    string ActiveExecutionTier,
    string CpuTeeKind,
    string GpuTeeKind,
    string DmVerityRootHash,
    string LaunchMeasurementHex,
    string VerifiedAtUtc,
    string RawQuoteJson);

internal sealed record ComputeSummaryResponse(
    long BalanceMicros,
    long SpentMicros,
    ComputeRow[] Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EnclaveAttestationProofWire? EnclaveAttestation = null);

internal sealed record ActDeliveredResponse(bool Delivered);

internal sealed record SpecialistOpenPayload(string AppId);

internal sealed record UiErrorResponse(
    string Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);

internal sealed record UnitViewportResponse(
    long Generation,
    WorkspaceViewRef? Target,
    ViewRef? Root,
    string? Error);

internal sealed record EmptyViewportResponse(
    long Revision,
    ViewRef? Root,
    string? Error);

internal sealed record TargetedViewportResponse(
    long Revision,
    WorkspaceViewRef? Target,
    ViewRef? Root,
    string? Error);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, MaxDepth = 128)]
[JsonSerializable(typeof(ConnectResponse))]
[JsonSerializable(typeof(ActDeliveredResponse))]
[JsonSerializable(typeof(SpecialistOpenPayload))]
[JsonSerializable(typeof(UiErrorResponse))]
[JsonSerializable(typeof(UnitViewportResponse))]
[JsonSerializable(typeof(EmptyViewportResponse))]
[JsonSerializable(typeof(TargetedViewportResponse))]
[JsonSerializable(typeof(AppUiEndpoints.ActRequest))]
[JsonSerializable(typeof(DesktopShellProjection))]
[JsonSerializable(typeof(PinVaultStatusSnapshot))]
[JsonSerializable(typeof(PinVaultEntryMeta))]
[JsonSerializable(typeof(PinVaultEntryMeta[]))]
[JsonSerializable(typeof(EnclaveAttestationProofWire))]
[JsonSerializable(typeof(ComputeSummaryResponse))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(DigitalBrain.UI.View))]
[JsonSerializable(typeof(WebBrowserView))]
[JsonSerializable(typeof(WorkspaceCommandRequest))]
[JsonSerializable(typeof(WorkspaceState))]
[JsonSerializable(typeof(ConfirmationEndpoints.ConfirmationAnswer))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserConnect))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserDisconnect))]
[JsonSerializable(typeof(WebBrowserEndpoints.BrowserUnavailable))]
[JsonSerializable(typeof(ProblemReportInput))]
[JsonSerializable(typeof(ProblemReport))]
[JsonSerializable(typeof(WorkspaceEndpoints.NavigationCommand))]
[JsonSerializable(typeof(WorkspaceEndpoints.NeuronCommand))]
internal sealed partial class ShellUiJsonContext : JsonSerializerContext;
