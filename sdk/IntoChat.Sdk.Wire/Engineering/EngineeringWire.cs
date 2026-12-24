using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Modules.Apps.Flows;

namespace IntoChat.Modules.Apps.Flows
{
    [JsonConverter(typeof(JsonStringEnumConverter<EngineeringHarnessKind>))]
    [GenerateSerializer, Alias("engineer.harness-kind")]
    public enum EngineeringHarnessKind
    {
        InoNative = 0,
        ClaudeCli = 1,
        CodexCli = 2,
    }

    public sealed record EngineerVerificationReceipt(
        string CommitSha,
        string? PullRequestUrl,
        string? PushedRef,
        bool BuildVerified,
        bool LiveVerified,
        string? CandidateHostKind = null,
        string? VerificationSummary = null,
        bool SelfReviewPassed = false,
        string? SelfReviewSummary = null);
}

namespace IntoChat.Modules.Devices
{
    [GenerateSerializer, Alias("devices.compute.engineering-request")]
    public sealed record ConnectedEngineeringRequest(
        [property: Id(0)] string JobId,
        [property: Id(1)] string BrainId,
        [property: Id(2)] string RunId,
        [property: Id(3)] string RepoSlug,
        [property: Id(4)] string Goal,
        [property: Id(5)] int ParallelInstances = 1,
        [property: Id(6)] string? RequestedBaseBranch = null,
        [property: Id(7)] bool RequirePlanRatification = false,
        [property: Id(8)] EngineeringHarnessKind Harness = EngineeringHarnessKind.InoNative,
        [property: Id(9)] string[]? CleanupTargets = null,
        [property: Id(10)] string? SlicesJson = null,
        [property: Id(11)] bool PauseAtApprovalGate = true,
        [property: Id(12)] string? TraceParent = null,
        [property: Id(13)] int TimeoutSeconds = 900);

    [GenerateSerializer, Alias("devices.compute.engineering-changeset")]
    public sealed record ConnectedEngineeringChangeSet(
        [property: Id(0)] string CommitSha,
        [property: Id(1)] string BaseSha,
        [property: Id(2)] string BranchName,
        [property: Id(3)] string Repository,
        [property: Id(4)] string[] ChangedFiles,
        [property: Id(5)] int Additions,
        [property: Id(6)] int Deletions,
        [property: Id(7)] string UnifiedDiff);

    [GenerateSerializer, Alias("devices.compute.engineering-response")]
    public sealed record ConnectedEngineeringResponse(
        [property: Id(0)] bool Ok,
        [property: Id(1)] string RunId,
        [property: Id(2)] string? FlowId = null,
        [property: Id(3)] string? Stage = null,
        [property: Id(4)] bool PausedAtApprovalGate = false,
        [property: Id(5)] ConnectedEngineeringChangeSet? ChangeSet = null,
        [property: Id(6)] EngineerVerificationReceipt? Receipt = null,
        [property: Id(7)] string[]? DiagnosticsAndTraces = null,
        [property: Id(8)] string? SummaryText = null,
        [property: Id(9)] string? Error = null,
        [property: Id(10)] string? ExecutedByMachineId = null);

    [GenerateSerializer, Alias("devices.compute.engineering-stream-chunk")]
    public sealed record EngineeringStreamChunk(
        [property: Id(0)] string? Stage = null,
        [property: Id(1)] string? Progress = null,
        [property: Id(2)] string? Stdout = null,
        [property: Id(3)] string? Stderr = null,
        [property: Id(4)] bool Done = false,
        [property: Id(5)] string? Error = null,
        [property: Id(6)] ConnectedEngineeringResponse? Result = null);
}

namespace IntoChat.Modules.Apps.Flows
{
    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(IntoChat.Modules.Devices.ConnectedEngineeringRequest))]
    [JsonSerializable(typeof(IntoChat.Modules.Devices.ConnectedEngineeringChangeSet))]
    [JsonSerializable(typeof(IntoChat.Modules.Devices.ConnectedEngineeringResponse))]
    [JsonSerializable(typeof(IntoChat.Modules.Devices.EngineeringStreamChunk))]
    public sealed partial class EngineeringWireJson : JsonSerializerContext;
}
