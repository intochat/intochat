using IntoChat.Sdk.UI.Protocol;
using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Host.Protocol.Compute;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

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

internal sealed record CompanionMascotRequest(string MascotId);

internal sealed record CompanionEnabledRequest(bool Enabled);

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
