using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Modules.Apps.DevBox;

public static class DevBoxTunnelProtocol
{
    public const string RemoteSynapseCapability = "devbox";
    public const string CapabilityId = "IDevBox";
}

[JsonSerializable(typeof(DevBoxPlacementKind))]
[JsonSerializable(typeof(DevBoxLifecycleState))]
[JsonSerializable(typeof(DevBoxPlacement))]
[JsonSerializable(typeof(DevBoxSpec))]
[JsonSerializable(typeof(WorktreeLease))]
[JsonSerializable(typeof(DevBoxInfo))]
[JsonSerializable(typeof(DevBoxCommandResult))]
[JsonSerializable(typeof(DevBoxRoslynEditKind))]
[JsonSerializable(typeof(DevBoxRoslynState))]
[JsonSerializable(typeof(DevBoxSymbolHit))]
[JsonSerializable(typeof(DevBoxSymbolHit[]))]
[JsonSerializable(typeof(DevBoxOutlineItem))]
[JsonSerializable(typeof(DevBoxOutlineItem[]))]
[JsonSerializable(typeof(DevBoxCallerHit))]
[JsonSerializable(typeof(DevBoxCallerHit[]))]
[JsonSerializable(typeof(DevBoxDiagnosticHit))]
[JsonSerializable(typeof(DevBoxDiagnosticHit[]))]
[JsonSerializable(typeof(DevBoxRoslynEdit))]
[JsonSerializable(typeof(DevBoxRoslynEdit[]))]
[JsonSerializable(typeof(DevBoxRoslynEditResult))]
[JsonSerializable(typeof(DevBoxAspireResource))]
[JsonSerializable(typeof(DevBoxAspireResource[]))]
[JsonSerializable(typeof(DevBoxAspireSpan))]
[JsonSerializable(typeof(DevBoxAspireSpan[]))]
[JsonSerializable(typeof(DevBoxAspireLogLine))]
[JsonSerializable(typeof(DevBoxAspireLogLine[]))]
[JsonSerializable(typeof(DevBoxAspireStatus))]
[JsonSerializable(typeof(DevBoxReadyChanged))]
[JsonSerializable(typeof(DevBoxGitChanged))]
[JsonSerializable(typeof(DevBoxWorkspaceMutated))]
[JsonSerializable(typeof(DevBoxRoslynEditsApplied))]
[JsonSerializable(typeof(AspireHostLifecycleChanged))]
[JsonSerializable(typeof(AspireResourceStateChanged))]
[JsonSerializable(typeof(AspireSpanErrored))]
[JsonSerializable(typeof(DevBoxAgentRequest))]
[JsonSerializable(typeof(DevBoxAgentResponse))]
[JsonSerializable(typeof(InoWorktreeSession))]
[JsonSerializable(typeof(InoWorktreeSession[]))]
[JsonSerializable(typeof(InoDartDiagnostic))]
[JsonSerializable(typeof(InoDartDiagnostic[]))]
[JsonSerializable(typeof(InoDartOutlineItem))]
[JsonSerializable(typeof(InoDartOutlineItem[]))]
[JsonSerializable(typeof(InoWorktreeCommitResult))]
[JsonSerializable(typeof(InoDelegatedMissionResult))]
public sealed partial class DevBoxJson : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DevBoxPlacementKind))]
[JsonSerializable(typeof(DevBoxLifecycleState))]
[JsonSerializable(typeof(DevBoxPlacement))]
[JsonSerializable(typeof(DevBoxSpec))]
[JsonSerializable(typeof(WorktreeLease))]
[JsonSerializable(typeof(DevBoxInfo))]
[JsonSerializable(typeof(DevBoxCommandResult))]
[JsonSerializable(typeof(DevBoxRoslynEditKind))]
[JsonSerializable(typeof(DevBoxRoslynState))]
[JsonSerializable(typeof(DevBoxSymbolHit))]
[JsonSerializable(typeof(DevBoxSymbolHit[]))]
[JsonSerializable(typeof(DevBoxOutlineItem))]
[JsonSerializable(typeof(DevBoxOutlineItem[]))]
[JsonSerializable(typeof(DevBoxCallerHit))]
[JsonSerializable(typeof(DevBoxCallerHit[]))]
[JsonSerializable(typeof(DevBoxDiagnosticHit))]
[JsonSerializable(typeof(DevBoxDiagnosticHit[]))]
[JsonSerializable(typeof(DevBoxRoslynEdit))]
[JsonSerializable(typeof(DevBoxRoslynEdit[]))]
[JsonSerializable(typeof(DevBoxRoslynEditResult))]
[JsonSerializable(typeof(DevBoxAspireResource))]
[JsonSerializable(typeof(DevBoxAspireResource[]))]
[JsonSerializable(typeof(DevBoxAspireSpan))]
[JsonSerializable(typeof(DevBoxAspireSpan[]))]
[JsonSerializable(typeof(DevBoxAspireLogLine))]
[JsonSerializable(typeof(DevBoxAspireLogLine[]))]
[JsonSerializable(typeof(DevBoxAspireStatus))]
[JsonSerializable(typeof(DevBoxReadyChanged))]
[JsonSerializable(typeof(DevBoxGitChanged))]
[JsonSerializable(typeof(DevBoxWorkspaceMutated))]
[JsonSerializable(typeof(DevBoxRoslynEditsApplied))]
[JsonSerializable(typeof(AspireHostLifecycleChanged))]
[JsonSerializable(typeof(AspireResourceStateChanged))]
[JsonSerializable(typeof(AspireSpanErrored))]
[JsonSerializable(typeof(DevBoxAgentRequest))]
[JsonSerializable(typeof(DevBoxAgentResponse))]
[JsonSerializable(typeof(InoWorktreeSession))]
[JsonSerializable(typeof(InoWorktreeSession[]))]
[JsonSerializable(typeof(InoDartDiagnostic))]
[JsonSerializable(typeof(InoDartDiagnostic[]))]
[JsonSerializable(typeof(InoDartOutlineItem))]
[JsonSerializable(typeof(InoDartOutlineItem[]))]
[JsonSerializable(typeof(InoWorktreeCommitResult))]
[JsonSerializable(typeof(InoDelegatedMissionResult))]
public sealed partial class DevBoxWireJson : JsonSerializerContext;

[GenerateSerializer, Alias("devbox.wire.request")]
public sealed record DevBoxAgentRequest(
    [property: Id(0)] string JobId,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string DevBoxKey,
    [property: Id(3)] string Operation,
    [property: Id(4)] string? WorktreeId = null,
    [property: Id(5)] string? WorkspaceRoot = null,
    [property: Id(6)] string? RelativePath = null,
    [property: Id(7)] string? RelativeDir = null,
    [property: Id(8)] string? Content = null,
    [property: Id(9)] string? DefaultBranch = null,
    [property: Id(10)] string? RepoSlugOrUrl = null,
    [property: Id(11)] string? Branch = null,
    [property: Id(12)] string? BaseRef = null,
    [property: Id(13)] string? CommitMessage = null,
    [property: Id(14)] string? ExpectedCommitSha = null,
    [property: Id(15)] string? GitToken = null,
    [property: Id(16)] string? Executable = null,
    [property: Id(17)] string[]? Args = null,
    [property: Id(18)] string? WorkingSubdir = null,
    [property: Id(19)] int TimeoutSeconds = 300,
    [property: Id(20)] string? SymbolQuery = null,
    [property: Id(21)] string? SymbolId = null,
    [property: Id(22)] string? ProjectName = null,
    [property: Id(23)] int Limit = 100,
    [property: Id(24)] DevBoxRoslynEdit[]? Edits = null,
    [property: Id(25)] string? AppHostPath = null,
    [property: Id(26)] string[]? ExtraArgs = null,
    [property: Id(27)] string? ResourceName = null,
    [property: Id(28)] bool ErrorsOnly = false)
{
    public DevBoxAgentRequest() : this("", "", "main", "status") { }
}

[GenerateSerializer, Alias("devbox.wire.response")]
public sealed record DevBoxAgentResponse(
    [property: Id(0)] bool Ok,
    [property: Id(1)] string? Error = null,
    [property: Id(2)] string? ExecutedByMachineId = null,
    [property: Id(3)] string? WorkspaceRoot = null,
    [property: Id(4)] string? ActiveBranch = null,
    [property: Id(5)] string? HeadSha = null,
    [property: Id(6)] WorktreeLease[]? Worktrees = null,
    [property: Id(7)] WorktreeLease? CreatedWorktree = null,
    [property: Id(8)] string? Diff = null,
    [property: Id(9)] string? CommitSha = null,
    [property: Id(10)] string[]? Files = null,
    [property: Id(11)] string? Content = null,
    [property: Id(12)] DevBoxCommandResult? CommandResult = null,
    [property: Id(13)] DevBoxRoslynState? RoslynState = null,
    [property: Id(14)] DevBoxSymbolHit[]? Symbols = null,
    [property: Id(15)] DevBoxOutlineItem[]? Outline = null,
    [property: Id(16)] DevBoxCallerHit[]? Callers = null,
    [property: Id(17)] DevBoxDiagnosticHit[]? Diagnostics = null,
    [property: Id(18)] DevBoxRoslynEditResult? EditResult = null,
    [property: Id(19)] DevBoxAspireStatus? AspireStatus = null,
    [property: Id(20)] DevBoxAspireResource[]? AspireResources = null,
    [property: Id(21)] DevBoxAspireSpan[]? AspireSpans = null,
    [property: Id(22)] DevBoxAspireLogLine[]? AspireLogs = null)
{
    public DevBoxAgentResponse() : this(false) { }
}

public interface ILocalDevBoxExecutor
{
    Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default);
}

public static class DevBoxComputeLanes
{
    public static readonly ComputeLane<DevBoxAgentRequest, DevBoxAgentResponse> DevBox = new(
        Name: "devbox",
        Capability: DevBoxTunnelProtocol.RemoteSynapseCapability,
        IsEligible: static node => node.IsEligibleForConnectedEngineering,
        RequestJson: DevBoxWireJson.Default.DevBoxAgentRequest,
        ResponseJson: DevBoxWireJson.Default.DevBoxAgentResponse,
        Timeout: static (request, _) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900)),
        StampExecutedBy: static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
            ? response with { ExecutedByMachineId = machine }
            : response,
        Target: "DevBox workspace execution (IDevBox)",
        Fallback: "Cloud DevBox container or local direct workspace");
}
