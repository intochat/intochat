using System.ComponentModel;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Devices;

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

public interface IPendingDeviceEnrollmentStore
{
    PendingDeviceEnrollmentInfo? Current { get; }
    PendingDeviceEnrollmentInfo Stage(Uri serverOrigin, Code code);
    bool TryConsume(out Uri? serverOrigin, out Code code);
    void Clear();
}

public interface IClientResourceConsent
{
    event Action? Changed;
    bool AllowWindowsFolderGateway { get; }
    bool AllowConsole { get; }
    void SetAllowWindowsFolderGateway(bool allow);
    void SetAllowConsole(bool allow);
}

public interface ILocalPcResourceExecutor
{
    Task<string[]> GetConsentedFolderLabelsAsync(CancellationToken ct = default);
    Task<PcResourceResponse> ExecuteAsync(PcResourceRequest request, CancellationToken ct = default);
}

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

[NeuronAlias("devices.pc-resource"), DefaultNeuronType("devices.pc-resource"), DefaultNeuronKey(DefaultKey)]
[Description("Discover connected Windows PCs, read/edit user-consented PC folders over the Circle relay, and request [PersonOnly] human approval to run confined shell commands on a connected PC.")]
public interface IRemotePcResource
{
    const string DefaultKey = "pc-resources";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), "devices.pc-resource", DefaultKey);

    [Orleans.Concurrency.ReadOnly, Description("List connected PCs for this brain with their online status, advertised capabilities, and consented folder labels.")]
    Task<ConnectedPcResourceNode[]> ListConnectedPcsAsync(CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Description("List files and directories inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry[]> ListFolderAsync(string rootLabel, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Description("Read a UTF-8 text file inside a user-consented folder on a connected PC.")]
    Task<string> ReadFileTextAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default);

    [Description("Write a UTF-8 text file inside a user-consented folder on a connected PC.")]
    Task WriteFileTextAsync(string rootLabel, string relativePath, string content, string? machineId = null, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Description("Search for files matching a pattern inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry[]> SearchFolderAsync(string rootLabel, string pattern, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Description("Stat a file or directory inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry?> StatPathAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default);

    [Description("Request [PersonOnly] human approval to run a confined shell command on a connected PC. Returns status='approval_required' with a planId until approved by the person, or executes once approved.")]
    Task<RemotePcShellOutcome> RunConsoleCommandAsync(
        string command, string? rootLabel = null, int timeoutSeconds = 60, string? machineId = null,
        string? approvedPlanId = null, CancellationToken cancellationToken = default);

    [Description("Owner-consented on-demand active window inspection (foreground window title, process name, and optional downscaled PNG screenshot). Strictly refused unless ownerConsented is true.")]
    Task<ActiveWindowCaptureResult> CaptureActiveWindowAsync(
        bool includeImage = true, bool ownerConsented = false, string? machineId = null, CancellationToken cancellationToken = default);
}

public sealed record ActiveWindowCaptureResult(
    bool Allowed, string? WindowTitle = null, string? ProcessName = null,
    string? ImagePngBase64 = null, string? SelectedFilePath = null, string? RefusalReason = null);
