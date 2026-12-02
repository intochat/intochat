using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Identity.Local.Machine;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Flows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

// Relayed chat against an advertised local runtime, streamed as DeviceChunk deltas with token usage on the last one.
internal sealed class ChatSynapseHandler(DeviceCapabilityReporter capabilities, ILogger logger, TimeProvider clock)
    : RemoteSynapseHandler<DeviceChatJob, DeviceChunk, DeviceChunk>(logger, clock)
{
    private static readonly ActivitySource Telemetry = new("IntoChat.OS.Modules.Devices");

    public override string Capability => RemoteSynapseCapabilities.Chat;

    protected override JsonTypeInfo<DeviceChatJob> RequestJson => DeviceWireJson.Default.DeviceChatJob;

    protected override JsonTypeInfo<DeviceChunk> ResultJson => DeviceWireJson.Default.DeviceChunk;

    protected override JsonTypeInfo<DeviceChunk> ChunkJson => DeviceWireJson.Default.DeviceChunk;

    protected override string JobId(DeviceChatJob request) => request.JobId;

    protected override string? Refusal(DeviceChatJob request)
        => capabilities.TryGetAdvertisedModel(request.Model, out _) ? null : "not-ready";

    // A unary chat answers the whole text as one terminal chunk.
    protected override async Task<DeviceChunk> RunAsync(DeviceChatJob request, CancellationToken ct)
    {
        var text = new StringBuilder();
        await foreach (var chunk in RunStreamingAsync(request, ct).ConfigureAwait(false))
        {
            text.Append(chunk.Delta);
            if (chunk.Done)
            {
                return chunk with { Delta = text.Length == 0 ? null : text.ToString() };
            }
        }

        return new DeviceChunk(text.Length == 0 ? null : text.ToString(), Done: true);
    }

    protected override async IAsyncEnumerable<DeviceChunk> RunStreamingAsync(DeviceChatJob job, [EnumeratorCancellation] CancellationToken ct)
    {
        using var activity = StartJobActivity(job);
        if (!capabilities.TryGetAdvertisedModel(job.Model, out var target))
        {
            yield return Failure(job, "not-ready");
            yield break;
        }

        var messages = new List<ChatMessage>(job.Messages.Length);
        foreach (var msg in job.Messages)
        {
            var role = msg.Role.ToLowerInvariant() switch
            {
                "system" => ChatRole.System,
                "assistant" => ChatRole.Assistant,
                _ => ChatRole.User,
            };
            messages.Add(new ChatMessage(role, msg.Text));
        }

        var chatOptions = new ChatOptions
        {
            ModelId = target.Card.Id.Value,
            Temperature = job.Temperature,
            MaxOutputTokens = job.MaxOutputTokens,
            Tools = null,
            ToolMode = ChatToolMode.None,
        };

        int? inputTokens = null;
        int? outputTokens = null;
        string? failure = null;
        using var client = target.Runtime.Chat(target.Card.Id);
        await using (var updates = client.GetStreamingResponseAsync(messages, chatOptions, ct).GetAsyncEnumerator(ct))
        {
            while (true)
            {
                ChatResponseUpdate update;
                try
                {
                    if (!await updates.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }

                    update = updates.Current;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error)
                {
                    // The type only: a runtime's message may echo the prompt.
                    Logger.LogWarning("Device job {JobId} on model {Model} failed with {ErrorType}.", job.JobId, job.Model, error.GetType().Name);
                    activity?.SetStatus(ActivityStatusCode.Error, error.GetType().Name);
                    failure = error.Message;
                    break;
                }

                foreach (var usage in update.Contents.OfType<UsageContent>())
                {
                    if (usage.Details.InputTokenCount is { } input)
                    {
                        inputTokens = (inputTokens ?? 0) + (int)Math.Min(input, int.MaxValue);
                    }

                    if (usage.Details.OutputTokenCount is { } output)
                    {
                        outputTokens = (outputTokens ?? 0) + (int)Math.Min(output, int.MaxValue);
                    }
                }

                if (!string.IsNullOrEmpty(update.Text))
                {
                    yield return new DeviceChunk(update.Text);
                }
            }
        }

        // Logged before the terminal chunk: the reader stops at it and never resumes this iterator.
        Logger.LogInformation(
            "Completed device job {JobId} on model {Model} (input_tokens={InputTokens}, output_tokens={OutputTokens}).",
            job.JobId,
            job.Model,
            inputTokens ?? 0,
            outputTokens ?? 0);
        yield return new DeviceChunk(null, Done: true, Error: failure, InputTokens: inputTokens, OutputTokens: outputTokens);
    }

    protected override DeviceChunk Failure(DeviceChatJob request, string error) => new(Delta: null, Done: true, Error: error);

    protected override DeviceChunk Terminal(DeviceChunk result, string? error) => result with { Done = true, Error = error ?? result.Error };

    protected override bool IsDone(DeviceChunk chunk) => chunk.Done;

    protected override DeviceChunk? ResultOf(DeviceChunk chunk) => chunk.Done ? chunk : null;

    protected override string? ErrorOf(DeviceChunk chunk) => chunk.Error;

    protected override DeviceChunk Unterminated(DeviceChatJob request, string? lastError) => new(Delta: null, Done: true, Error: lastError);

    private static Activity? StartJobActivity(DeviceChatJob job)
    {
        Activity? activity;
        if (!string.IsNullOrWhiteSpace(job.TraceParent)
            && ActivityContext.TryParse(job.TraceParent, traceState: null, isRemote: true, out var parentContext))
        {
            activity = Telemetry.StartActivity("devices.worker.job", ActivityKind.Consumer, parentContext);
            if (activity is null)
            {
                activity = new Activity("devices.worker.job");
                activity.SetParentId(parentContext.TraceId, parentContext.SpanId, parentContext.TraceFlags);
                activity.Start();
            }
        }
        else
        {
            activity = Telemetry.StartActivity("devices.worker.job", ActivityKind.Consumer);
        }

        activity?.SetTag("job.id", job.JobId);
        activity?.SetTag("gen_ai.request.model", job.Model);
        return activity;
    }
}

// Plane 1 connected sandbox jobs on the local UnitHost, refused fail-closed unless this PC consents to client code.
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
        return compute.IsClientCodeSandboxConsentedWith(capabilities.EffectiveAllowClientCodeSandbox(compute))
            ? null
            : "consent-disabled";
    }

    protected override Task<ConnectedSandboxResponse> RunAsync(ConnectedSandboxRequest request, CancellationToken ct)
        => localSandbox.ExecuteAsync(request, ct);

    protected override IAsyncEnumerable<SandboxStreamChunk> RunStreamingAsync(ConnectedSandboxRequest request, CancellationToken ct)
        => localSandbox is IStreamingLocalSandboxExecutor streaming
            ? streaming.ExecuteStreamingAsync(request, ct)
            : base.RunStreamingAsync(request, ct);

    protected override ConnectedSandboxResponse Failure(ConnectedSandboxRequest request, string error)
        => new(Handled: false, ResultJson: null, UpdatedStateJson: null, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override SandboxStreamChunk Terminal(ConnectedSandboxResponse result, string? error)
        => new(Done: true, Error: error, Result: result);

    protected override bool IsDone(SandboxStreamChunk chunk) => chunk.Done;

    protected override ConnectedSandboxResponse? ResultOf(SandboxStreamChunk chunk) => chunk.Result;

    protected override string? ErrorOf(SandboxStreamChunk chunk) => chunk.Error;

    // A sandbox stream that ended cleanly without a result still ran the command.
    protected override ConnectedSandboxResponse Unterminated(ConnectedSandboxRequest request, string? lastError)
        => new(Handled: true, ResultJson: null, UpdatedStateJson: null, Error: null, ExecutedByMachineId: thisMachine.Value);

    protected override ConnectedSandboxResponse StampResult(ConnectedSandboxResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override SandboxStreamChunk StampChunk(SandboxStreamChunk chunk)
        => chunk.Result is null ? chunk : chunk with { Result = StampResult(chunk.Result) };
}

// Plane 2 connected engineering jobs, refused fail-closed unless AllowConnectedEngineering is on (never falling back to
// AllowClientCodeSandbox) and capped at the request's clamped execution timeout.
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
        => capabilities.EffectiveAllowConnectedEngineering()
            ? null
            : "consent-disabled: AllowConnectedEngineering is disabled on this PC.";

    protected override TimeSpan? Budget(ConnectedEngineeringRequest request) => TimeSpan.FromSeconds(TimeoutSeconds(request));

    protected override string TimeoutMessage(ConnectedEngineeringRequest request)
        => $"Local Plane 2 engineering job exceeded {TimeoutSeconds(request)}s execution cap.";

    protected override Task<ConnectedEngineeringResponse> RunAsync(ConnectedEngineeringRequest request, CancellationToken ct)
        => localEngineeringExecutor.ExecuteAsync(request, ct);

    protected override IAsyncEnumerable<EngineeringStreamChunk> RunStreamingAsync(ConnectedEngineeringRequest request, CancellationToken ct)
        => localEngineeringExecutor is IStreamingLocalEngineeringExecutor streaming
            ? streaming.ExecuteStreamingAsync(request, ct)
            : base.RunStreamingAsync(request, ct);

    protected override ConnectedEngineeringResponse Failure(ConnectedEngineeringRequest request, string error)
        => new(Ok: false, RunId: request.RunId, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override EngineeringStreamChunk Terminal(ConnectedEngineeringResponse result, string? error)
        => new(Done: true, Error: error, Result: result);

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

// Mode B PC resource jobs (consented folders, [PersonOnly] console), refused fail-closed without consent or approval proof.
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
        if (!isConsole && !isFolder)
        {
            return $"unsupported-capability: '{request.Capability}' is not supported on this PC.";
        }

        if (isFolder && !capabilities.EffectiveAllowWindowsFolderGateway())
        {
            return "consent-disabled: IWindowsFolderGateway is disabled on this PC.";
        }

        if (isConsole && !capabilities.EffectiveAllowConsole())
        {
            return "consent-disabled: IConsole is disabled on this PC.";
        }

        return isConsole && string.IsNullOrWhiteSpace(request.ApprovalToken)
            ? "person-approval-required: IConsole requires [PersonOnly] human approval proof."
            : null;
    }

    protected override Task<PcResourceResponse> RunAsync(PcResourceRequest request, CancellationToken ct)
        => localResourceExecutor.ExecuteAsync(request, ct);

    protected override PcResourceResponse Failure(PcResourceRequest request, string error)
        => new(Ok: false, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override PcResourceResponse Terminal(PcResourceResponse result, string? error) => result;

    protected override bool IsDone(PcResourceResponse chunk) => true;

    protected override PcResourceResponse? ResultOf(PcResourceResponse chunk) => chunk;

    protected override string? ErrorOf(PcResourceResponse chunk) => chunk.Error;

    protected override PcResourceResponse StampResult(PcResourceResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override PcResourceResponse StampChunk(PcResourceResponse chunk) => StampResult(chunk);
}

// DevBox workspace / Roslyn / Aspire execution on a Paired PC, refused fail-closed unless AllowConnectedEngineering is enabled.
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
        => capabilities.EffectiveAllowConnectedEngineering()
            ? null
            : "consent-disabled: AllowConnectedEngineering is disabled on this PC.";

    protected override TimeSpan? Budget(DevBoxAgentRequest request)
        => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900));

    protected override string TimeoutMessage(DevBoxAgentRequest request)
        => $"Local DevBox operation '{request.Operation}' exceeded {Math.Clamp(request.TimeoutSeconds, 15, 900)}s execution cap.";

    protected override Task<DevBoxAgentResponse> RunAsync(DevBoxAgentRequest request, CancellationToken ct)
        => localDevBoxExecutor.ExecuteAsync(request, ct);

    protected override DevBoxAgentResponse Failure(DevBoxAgentRequest request, string error)
        => new(Ok: false, Error: error, ExecutedByMachineId: thisMachine.Value);

    protected override DevBoxAgentResponse Terminal(DevBoxAgentResponse result, string? error)
        => string.IsNullOrWhiteSpace(error) ? result : result with { Ok = false, Error = error };

    protected override bool IsDone(DevBoxAgentResponse chunk) => true;

    protected override DevBoxAgentResponse? ResultOf(DevBoxAgentResponse chunk) => chunk;

    protected override string? ErrorOf(DevBoxAgentResponse chunk) => chunk.Error;

    protected override DevBoxAgentResponse StampResult(DevBoxAgentResponse result)
        => string.IsNullOrWhiteSpace(result.ExecutedByMachineId) ? result with { ExecutedByMachineId = thisMachine.Value } : result;

    protected override DevBoxAgentResponse StampChunk(DevBoxAgentResponse chunk) => StampResult(chunk);
}
