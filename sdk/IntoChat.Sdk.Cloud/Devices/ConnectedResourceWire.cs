using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
namespace IntoChat.Sdk.Cloud.Devices;

[GenerateSerializer, Alias("devices.compute.pc-resource-request")]
public sealed record PcResourceRequest(
    [property: Id(0)] string JobId, [property: Id(1)] string BrainId, [property: Id(2)] string Capability,
    [property: Id(3)] string Operation, [property: Id(4)] string? PayloadJson = null,
    [property: Id(5)] string? ApprovalToken = null, [property: Id(6)] int TimeoutSeconds = 60);

[GenerateSerializer, Alias("devices.compute.pc-resource-response")]
public sealed record PcResourceResponse(
    [property: Id(0)] bool Ok, [property: Id(1)] string? ResultJson = null,
    [property: Id(2)] string? Error = null, [property: Id(3)] string? ExecutedByMachineId = null);

[GenerateSerializer, Alias("devices.compute.sandbox-stream-chunk")]
public sealed record SandboxStreamChunk(
    [property: Id(0)] string? Stdout = null, [property: Id(1)] string? Stderr = null, [property: Id(2)] string? Progress = null,
    [property: Id(3)] bool Done = false, [property: Id(4)] string? Error = null, [property: Id(5)] ConnectedSandboxResponse? Result = null);

[GenerateSerializer, Alias("devices.compute.resource-entry")]
public sealed record ConnectedResourceEntry(
    [property: Id(0)] string Name, [property: Id(1)] string RelativePath, [property: Id(2)] bool IsDirectory,
    [property: Id(3)] long SizeBytes, [property: Id(4)] DateTimeOffset LastModifiedUtc);

public sealed record FolderResourcePayload(string? RootLabel = null, string? RelativePath = null, string? Content = null, string? SearchPattern = null);
public sealed record ConsoleResourcePayload(string Command, string? RootLabel = null, string? WorkingDirectory = null, string? ApprovalPlanId = null);
public sealed record FolderResourceResult(string? TextContent = null, bool? Exists = null, ConnectedResourceEntry[]? Entries = null);
public sealed record ConsoleResourceResult(int ExitCode, string StandardOutput, string StandardError);
public sealed record PendingDeviceEnrollmentInfo(Uri ServerOrigin, DateTimeOffset ReceivedAt, DateTimeOffset ExpiresAt);

[GenerateSerializer, Alias("devices.pc-resource.node")]
public sealed record ConnectedPcResourceNode(
    [property: Id(0)] string MachineId, [property: Id(1)] string DeviceName, [property: Id(2)] bool Online,
    [property: Id(3)] bool AllowsFolders, [property: Id(4)] bool AllowsConsole, [property: Id(5)] bool AllowsCodeSandbox,
    [property: Id(6)] string[] ConsentedFolders);

[GenerateSerializer, Alias("devices.pc-resource.shell-outcome")]
public sealed record RemotePcShellOutcome(
    [property: Id(0)] string Status, [property: Id(1)] string? PlanId = null, [property: Id(2)] int? ExitCode = null,
    [property: Id(3)] string? StandardOutput = null, [property: Id(4)] string? StandardError = null,
    [property: Id(5)] string? Error = null, [property: Id(6)] string? ExecutedByMachineId = null);

public sealed record ActiveWindowCaptureResult(
    bool Allowed, string? WindowTitle = null, string? ProcessName = null,
    string? ImagePngBase64 = null, string? SelectedFilePath = null, string? RefusalReason = null);
