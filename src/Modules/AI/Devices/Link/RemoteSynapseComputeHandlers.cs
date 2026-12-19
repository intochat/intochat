using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Flows;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed class SandboxSynapseHandler(
    ILocalSandboxExecutor localSandbox,
    DeviceCapabilityReporter capabilities,
    MachineId thisMachine,
    ILogger logger,
    TimeProvider clock)
    : RemoteSynapseHandler<ConnectedSandboxRequest, ConnectedSandboxResponse, SandboxStreamChunk>(logger, clock)
{
    public override string Capability => RemoteSynapseCapabilities.Sandbox;
    protected override JsonTypeInfo<ConnectedSandboxRequest> RequestJson => DeviceWireJson.Default.ConnectedSandboxRequest;
    protected override JsonTypeInfo<ConnectedSandboxResponse> ResultJson => DeviceWireJson.Default.ConnectedSandboxResponse;
    protected override JsonTypeInfo<SandboxStreamChunk> ChunkJson => DeviceWireJson.Default.SandboxStreamChunk;
    protected override string JobId(ConnectedSandboxRequest request) => request.JobId;

    protected override string? Refusal(ConnectedSandboxRequest request)
    {
        var compute = capabilities.CurrentComputeOptions();
        return compute.IsClientCodeSandboxConsentedWith(capabilities.EffectiveAllowClientCodeSandbox(compute)) ? null : "consent-disabled";
    }

    protected override Task<ConnectedSandboxResponse> RunAsync(ConnectedSandboxRequest request, CancellationToken ct)
        => localSandbox.ExecuteAsync(request, ct);

    protected override IAsyncEnumerable<SandboxStreamChunk> RunStreamingAsync(ConnectedSandboxRequest request, CancellationToken ct)
        => localSandbox is IStreamingLocalSandboxExecutor streaming ? streaming.ExecuteStreamingAsync(request, ct) : base.RunStreamingAsync(request, ct);

    protected override ConnectedSandboxResponse Failure(ConnectedSandboxRequest request, string error)
        => new(Handled: false, ResultJson: null, UpdatedStateJson: null, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override SandboxStreamChunk Terminal(ConnectedSandboxResponse result, string? error) => new(Done: true, Error: error, Result: result);
    protected override bool IsDone(SandboxStreamChunk chunk) => chunk.Done;
    protected override ConnectedSandboxResponse? ResultOf(SandboxStreamChunk chunk) => chunk.Result;
    protected override string? ErrorOf(SandboxStreamChunk chunk) => chunk.Error;
    protected override ConnectedSandboxResponse Unterminated(ConnectedSandboxRequest request, string? lastError)
        => new(Handled: true, ResultJson: null, UpdatedStateJson: null, Error: null, ExecutedByMachineId: thisMachine.Value);

    protected override ConnectedSandboxResponse StampResult(ConnectedSandboxResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override SandboxStreamChunk StampChunk(SandboxStreamChunk chunk)
        => chunk.Result is null ? chunk : chunk with { Result = StampResult(chunk.Result) };
}

internal sealed class EngineeringSynapseHandler(
    ILocalEngineeringExecutor localEngineeringExecutor,
    DeviceCapabilityReporter capabilities,
    MachineId thisMachine,
    ILogger logger,
    TimeProvider clock)
    : RemoteSynapseHandler<ConnectedEngineeringRequest, ConnectedEngineeringResponse, EngineeringStreamChunk>(logger, clock)
{
    public override string Capability => RemoteSynapseCapabilities.Engineering;
    protected override JsonTypeInfo<ConnectedEngineeringRequest> RequestJson => EngineeringWireJson.Default.ConnectedEngineeringRequest;
    protected override JsonTypeInfo<ConnectedEngineeringResponse> ResultJson => EngineeringWireJson.Default.ConnectedEngineeringResponse;
    protected override JsonTypeInfo<EngineeringStreamChunk> ChunkJson => EngineeringWireJson.Default.EngineeringStreamChunk;
    protected override string JobId(ConnectedEngineeringRequest request) => request.JobId;

    protected override string? Refusal(ConnectedEngineeringRequest request)
        => capabilities.EffectiveAllowConnectedEngineering() ? null : "consent-disabled: AllowConnectedEngineering is disabled on this PC.";

    protected override TimeSpan? Budget(ConnectedEngineeringRequest request) => TimeSpan.FromSeconds(TimeoutSeconds(request));
    protected override string TimeoutMessage(ConnectedEngineeringRequest request) => $"Local Plane 2 engineering job exceeded {TimeoutSeconds(request)}s execution cap.";
    protected override Task<ConnectedEngineeringResponse> RunAsync(ConnectedEngineeringRequest request, CancellationToken ct) => localEngineeringExecutor.ExecuteAsync(request, ct);

    protected override IAsyncEnumerable<EngineeringStreamChunk> RunStreamingAsync(ConnectedEngineeringRequest request, CancellationToken ct)
        => localEngineeringExecutor is IStreamingLocalEngineeringExecutor streaming ? streaming.ExecuteStreamingAsync(request, ct) : base.RunStreamingAsync(request, ct);

    protected override ConnectedEngineeringResponse Failure(ConnectedEngineeringRequest request, string error)
        => new(Ok: false, RunId: request.RunId, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override EngineeringStreamChunk Terminal(ConnectedEngineeringResponse result, string? error) => new(Done: true, Error: error, Result: result);
    protected override bool IsDone(EngineeringStreamChunk chunk) => chunk.Done;
    protected override ConnectedEngineeringResponse? ResultOf(EngineeringStreamChunk chunk) => chunk.Result;
    protected override string? ErrorOf(EngineeringStreamChunk chunk) => chunk.Error;
    protected override ConnectedEngineeringResponse Unterminated(ConnectedEngineeringRequest request, string? lastError)
        => Failure(request, lastError ?? "Streaming engineering execution completed without a terminal result.");

    protected override ConnectedEngineeringResponse StampResult(ConnectedEngineeringResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override EngineeringStreamChunk StampChunk(EngineeringStreamChunk chunk)
        => chunk.Result is null ? chunk : chunk with { Result = StampResult(chunk.Result) };

    private static int TimeoutSeconds(ConnectedEngineeringRequest request) => Math.Clamp(request.TimeoutSeconds, 15, 900);
}

internal sealed class PcResourceSynapseHandler(
    ILocalPcResourceExecutor localResourceExecutor,
    DeviceCapabilityReporter capabilities,
    MachineId thisMachine,
    ILogger logger,
    TimeProvider clock)
    : RemoteSynapseHandler<PcResourceRequest, PcResourceResponse, PcResourceResponse>(logger, clock)
{
    public override string Capability => RemoteSynapseCapabilities.PcResource;
    protected override JsonTypeInfo<PcResourceRequest> RequestJson => DeviceWireJson.Default.PcResourceRequest;
    protected override JsonTypeInfo<PcResourceResponse> ResultJson => DeviceWireJson.Default.PcResourceResponse;
    protected override JsonTypeInfo<PcResourceResponse> ChunkJson => DeviceWireJson.Default.PcResourceResponse;
    protected override string JobId(PcResourceRequest request) => request.JobId;

    protected override string? Refusal(PcResourceRequest request)
    {
        var isConsole = string.Equals(request.Capability, ClientComputeConsentPolicy.ConsoleCapability, StringComparison.Ordinal);
        var isFolder = string.Equals(request.Capability, ClientComputeConsentPolicy.WindowsFolderGatewayCapability, StringComparison.Ordinal);
        if (!isConsole && !isFolder) { return $"unsupported-capability: '{request.Capability}' is not supported on this PC."; }
        if (isFolder && !capabilities.EffectiveAllowWindowsFolderGateway()) { return "consent-disabled: IWindowsFolderGateway is disabled on this PC."; }
        if (isConsole && !capabilities.EffectiveAllowConsole()) { return "consent-disabled: IConsole is disabled on this PC."; }
        return isConsole && string.IsNullOrWhiteSpace(request.ApprovalToken) ? "person-approval-required: IConsole requires [PersonOnly] human approval proof." : null;
    }

    protected override Task<PcResourceResponse> RunAsync(PcResourceRequest request, CancellationToken ct) => localResourceExecutor.ExecuteAsync(request, ct);
    protected override PcResourceResponse Failure(PcResourceRequest request, string error) => new(Ok: false, Error: error, ExecutedByMachineId: thisMachine.Value);
    protected override PcResourceResponse Terminal(PcResourceResponse result, string? error) => result;
    protected override bool IsDone(PcResourceResponse chunk) => true;
    protected override PcResourceResponse? ResultOf(PcResourceResponse chunk) => chunk;
    protected override string? ErrorOf(PcResourceResponse chunk) => chunk.Error;

    protected override PcResourceResponse StampResult(PcResourceResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override PcResourceResponse StampChunk(PcResourceResponse chunk) => StampResult(chunk);
}

internal sealed class DevBoxSynapseHandler(
    ILocalDevBoxExecutor localDevBoxExecutor,
    DeviceCapabilityReporter capabilities,
    MachineId thisMachine,
    ILogger logger,
    TimeProvider clock)
    : RemoteSynapseHandler<DevBoxAgentRequest, DevBoxAgentResponse, DevBoxAgentResponse>(logger, clock)
{
    public override string Capability => DevBoxTunnelProtocol.RemoteSynapseCapability;
    protected override JsonTypeInfo<DevBoxAgentRequest> RequestJson => DevBoxWireJson.Default.DevBoxAgentRequest;
    protected override JsonTypeInfo<DevBoxAgentResponse> ResultJson => DevBoxWireJson.Default.DevBoxAgentResponse;
    protected override JsonTypeInfo<DevBoxAgentResponse> ChunkJson => DevBoxWireJson.Default.DevBoxAgentResponse;
    protected override string JobId(DevBoxAgentRequest request) => request.JobId;

    protected override string? Refusal(DevBoxAgentRequest request)
        => capabilities.EffectiveAllowConnectedEngineering() ? null : "consent-disabled: AllowConnectedEngineering is disabled on this PC.";

    protected override TimeSpan? Budget(DevBoxAgentRequest request) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900));
    protected override string TimeoutMessage(DevBoxAgentRequest request) => $"Local DevBox operation '{request.Operation}' exceeded {Math.Clamp(request.TimeoutSeconds, 15, 900)}s execution cap.";
    protected override Task<DevBoxAgentResponse> RunAsync(DevBoxAgentRequest request, CancellationToken ct) => localDevBoxExecutor.ExecuteAsync(request, ct);
    protected override DevBoxAgentResponse Failure(DevBoxAgentRequest request, string error) => new(Ok: false, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override DevBoxAgentResponse Terminal(DevBoxAgentResponse result, string? error)
        => string.IsNullOrWhiteSpace(error) ? result : result with { Ok = false, Error = error };

    protected override bool IsDone(DevBoxAgentResponse chunk) => true;
    protected override DevBoxAgentResponse? ResultOf(DevBoxAgentResponse chunk) => chunk;
    protected override string? ErrorOf(DevBoxAgentResponse chunk) => chunk.Error;

    protected override DevBoxAgentResponse StampResult(DevBoxAgentResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override DevBoxAgentResponse StampChunk(DevBoxAgentResponse chunk) => StampResult(chunk);
}
