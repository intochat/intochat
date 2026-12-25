using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Modules.Apps.DevBox;

public static class DevBoxTunnelProtocol
{
    public const string RemoteSynapseCapability = "devbox";
    public const string CapabilityId = "IDevBox";
}

[JsonConverter(typeof(JsonStringEnumConverter<DevBoxPlacementKind>))]
[GenerateSerializer, Alias("devbox.placement-kind")]
public enum DevBoxPlacementKind
{
    [JsonStringEnumMemberName("unassigned")]
    Unassigned = 0,

    [JsonStringEnumMemberName("local-direct")]
    LocalDirect = 1,

    [JsonStringEnumMemberName("paired-pc")]
    PairedPc = 2,

    [JsonStringEnumMemberName("cloud-container")]
    CloudContainer = 3,

    [JsonStringEnumMemberName("orchestrated-slot")]
    OrchestratedSlot = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter<DevBoxLifecycleState>))]
[GenerateSerializer, Alias("devbox.lifecycle-state")]
public enum DevBoxLifecycleState
{
    [JsonStringEnumMemberName("uninitialized")]
    Uninitialized = 0,

    [JsonStringEnumMemberName("ready")]
    Ready = 1,

    [JsonStringEnumMemberName("hibernated")]
    Hibernated = 2,

    [JsonStringEnumMemberName("offline")]
    Offline = 3,

    [JsonStringEnumMemberName("error")]
    Error = 4,
}

[GenerateSerializer, Alias("devbox.placement")]
public sealed record DevBoxPlacement(
    [property: Id(0)] DevBoxPlacementKind Kind,
    [property: Id(1)] string? MachineId = null,
    [property: Id(2)] string? Endpoint = null,
    [property: Id(3)] string? WorkspaceRoot = null)
{
    public DevBoxPlacement() : this(DevBoxPlacementKind.Unassigned) { }
}

[GenerateSerializer, Alias("devbox.spec")]
public sealed record DevBoxSpec(
    [property: Id(0)] DevBoxPlacementKind? PreferredPlacement = null,
    [property: Id(1)] string? PreferredMachineId = null,
    [property: Id(2)] string? ContainerEndpoint = null,
    [property: Id(3)] string? WorkspaceRoot = null,
    [property: Id(4)] string? RepoSlugOrUrl = null,
    [property: Id(5)] string? DefaultBranch = null,
    [property: Id(6)] string? ImageTag = null)
{
    public DevBoxSpec() : this(null, null, null, null, null, null, null) { }
}

[GenerateSerializer, Alias("devbox.worktree-lease")]
public sealed record WorktreeLease(
    [property: Id(0)] string WorktreeId,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string BaseRef,
    [property: Id(3)] string BaseSha,
    [property: Id(4)] string RelativePath,
    [property: Id(5)] DateTimeOffset CreatedAt)
{
    public WorktreeLease() : this("", "", "main", "", "", DateTimeOffset.MinValue) { }
}

[GenerateSerializer, Alias("devbox.info")]
public sealed record DevBoxInfo(
    [property: Id(0)] string Key,
    [property: Id(1)] DevBoxLifecycleState Lifecycle,
    [property: Id(2)] DevBoxPlacement Placement,
    [property: Id(3)] string? RepoSlugOrUrl = null,
    [property: Id(4)] string? ActiveBranch = null,
    [property: Id(5)] string? HeadSha = null,
    [property: Id(6)] WorktreeLease[]? Worktrees = null,
    [property: Id(7)] DateTimeOffset UpdatedAt = default,
    [property: Id(8)] string? Detail = null)
{
    public DevBoxInfo() : this("main", DevBoxLifecycleState.Uninitialized, new DevBoxPlacement(), null, null, null, [], DateTimeOffset.MinValue, null) { }
}

[GenerateSerializer, Alias("devbox.command-result")]
public sealed record DevBoxCommandResult(
    [property: Id(0)] int ExitCode,
    [property: Id(1)] string Stdout,
    [property: Id(2)] string Stderr,
    [property: Id(3)] long DurationMs,
    [property: Id(4)] bool TimedOut = false)
{
    public DevBoxCommandResult() : this(0, "", "", 0, false) { }
}

[GenerateSerializer, Alias("devbox.aspire.resource")]
public sealed record DevBoxAspireResource(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] string State,
    [property: Id(3)] string[] Endpoints,
    [property: Id(4)] string? PreviewUrl = null,
    [property: Id(5)] int? ProcessId = null)
{
    public DevBoxAspireResource() : this("", "project", "Unknown", [], null, null) { }
}

[GenerateSerializer, Alias("devbox.aspire.span")]
public sealed record DevBoxAspireSpan(
    [property: Id(0)] string TraceId,
    [property: Id(1)] string SpanId,
    [property: Id(2)] string? ParentSpanId,
    [property: Id(3)] string ServiceName,
    [property: Id(4)] string Name,
    [property: Id(5)] string Kind,
    [property: Id(6)] DateTimeOffset StartTimeUtc,
    [property: Id(7)] double DurationMs,
    [property: Id(8)] string StatusCode,
    [property: Id(9)] string? StatusMessage,
    [property: Id(10)] int? HttpStatusCode,
    [property: Id(11)] bool IsError)
{
    public DevBoxAspireSpan() : this("", "", null, "", "", "Internal", DateTimeOffset.MinValue, 0, "Unset", null, null, false) { }
}

[GenerateSerializer, Alias("devbox.aspire.log-line")]
public sealed record DevBoxAspireLogLine(
    [property: Id(0)] DateTimeOffset Timestamp,
    [property: Id(1)] string Resource,
    [property: Id(2)] string Stream,
    [property: Id(3)] string Message)
{
    public DevBoxAspireLogLine() : this(DateTimeOffset.MinValue, "", "stdout", "") { }
}

[GenerateSerializer, Alias("devbox.aspire.status")]
public sealed record DevBoxAspireStatus(
    [property: Id(0)] bool Running,
    [property: Id(1)] string? AppHostPath,
    [property: Id(2)] string? OtlpEndpoint,
    [property: Id(3)] string? PreviewBaseUrl,
    [property: Id(4)] DevBoxAspireResource[] Resources,
    [property: Id(5)] int ErrorSpanCount,
    [property: Id(6)] string? LastError,
    [property: Id(7)] DateTimeOffset UpdatedAt)
{
    public DevBoxAspireStatus() : this(false, null, null, null, [], 0, null, DateTimeOffset.MinValue) { }
}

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
    [property: Id(23)] int Limit = 100,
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
    [property: Id(19)] DevBoxAspireStatus? AspireStatus = null,
    [property: Id(20)] DevBoxAspireResource[]? AspireResources = null,
    [property: Id(21)] DevBoxAspireSpan[]? AspireSpans = null,
    [property: Id(22)] DevBoxAspireLogLine[]? AspireLogs = null)
{
    public DevBoxAgentResponse() : this(false) { }
}

[GenerateSerializer, Alias("ino.workbench.worktree")]
public sealed record InoWorktreeSession(
    [property: Id(0)] string WorktreeId,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string BaseRef,
    [property: Id(3)] string BaseSha,
    [property: Id(4)] string RepositoryPath,
    [property: Id(5)] string WorktreePath,
    [property: Id(6)] string? OriginUrl)
{
    public InoWorktreeSession() : this("", "", "", "", "", "", null) { }
}

[GenerateSerializer, Alias("ino.workbench.dart-diagnostic")]
public sealed record InoDartDiagnostic(
    [property: Id(0)] string Code,
    [property: Id(1)] string Severity,
    [property: Id(2)] string Message,
    [property: Id(3)] string RelativePath,
    [property: Id(4)] int Line,
    [property: Id(5)] int Column)
{
    public InoDartDiagnostic() : this("", "", "", "", 0, 0) { }
}

[GenerateSerializer, Alias("ino.workbench.dart-outline-item")]
public sealed record InoDartOutlineItem(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Name,
    [property: Id(2)] string Signature,
    [property: Id(3)] int Line)
{
    public InoDartOutlineItem() : this("", "", "", 0) { }
}

[GenerateSerializer, Alias("ino.workbench.commit-result")]
public sealed record InoWorktreeCommitResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string BranchName,
    [property: Id(2)] string CommitSha,
    [property: Id(3)] string[] ChangedFiles,
    [property: Id(4)] string DiffPreview,
    [property: Id(5)] bool PushedToRemote,
    [property: Id(6)] string? RemoteRef,
    [property: Id(7)] string? Detail)
{
    public InoWorktreeCommitResult() : this(false, "", "", [], "", false, null, null) { }
}

[GenerateSerializer, Alias("ino.workbench.merge-result")]
public sealed record InoWorktreeMergeResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string TargetBranch,
    [property: Id(2)] string CommitSha,
    [property: Id(3)] bool WorktreeCleaned,
    [property: Id(4)] string Detail)
{
    public InoWorktreeMergeResult() : this(false, "", "", false, "") { }
}

[GenerateSerializer, Alias("ino.workbench.delegated-mission")]
public sealed record InoDelegatedMissionResult(
    [property: Id(0)] bool Routed,
    [property: Id(1)] string TargetExperience,
    [property: Id(2)] string ConversationId,
    [property: Id(3)] string EntryId,
    [property: Id(4)] string Summary)
{
    public InoDelegatedMissionResult() : this(false, "", "", "", "") { }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DevBoxPlacementKind))]
[JsonSerializable(typeof(DevBoxLifecycleState))]
[JsonSerializable(typeof(DevBoxPlacement))]
[JsonSerializable(typeof(DevBoxSpec))]
[JsonSerializable(typeof(WorktreeLease))]
[JsonSerializable(typeof(DevBoxInfo))]
[JsonSerializable(typeof(DevBoxCommandResult))]
[JsonSerializable(typeof(DevBoxAspireResource))]
[JsonSerializable(typeof(DevBoxAspireResource[]))]
[JsonSerializable(typeof(DevBoxAspireSpan))]
[JsonSerializable(typeof(DevBoxAspireSpan[]))]
[JsonSerializable(typeof(DevBoxAspireLogLine))]
[JsonSerializable(typeof(DevBoxAspireLogLine[]))]
[JsonSerializable(typeof(DevBoxAspireStatus))]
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
