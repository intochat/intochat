using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;
using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;

namespace IntoChat.Sdk.Cloud.Devices.Routing;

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

[NeuronAlias("devices.pc-resource"), DefaultNeuronType("devices.pc-resource"), DefaultNeuronKey(DefaultKey)]
[Description("Discover connected Windows PCs, read/edit user-consented PC folders over the Circle relay, and request [PersonOnly] human approval to run confined shell commands on a connected PC.")]
public interface IRemotePcResource
{
    const string DefaultKey = "pc-resources";

    static NeuronId Key(string brainId) => new(new BrainId(brainId), "devices.pc-resource", DefaultKey);

    [ReadOnly, Description("List connected PCs for this brain with their online status, advertised capabilities, and consented folder labels.")]
    Task<ConnectedPcResourceNode[]> ListConnectedPcsAsync(CancellationToken cancellationToken = default);

    [ReadOnly, Description("List files and directories inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry[]> ListFolderAsync(string rootLabel, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default);

    [ReadOnly, Description("Read a UTF-8 text file inside a user-consented folder on a connected PC.")]
    Task<string> ReadFileTextAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default);

    [Description("Write a UTF-8 text file inside a user-consented folder on a connected PC.")]
    Task WriteFileTextAsync(string rootLabel, string relativePath, string content, string? machineId = null, CancellationToken cancellationToken = default);

    [ReadOnly, Description("Search for files matching a pattern inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry[]> SearchFolderAsync(string rootLabel, string pattern, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default);

    [ReadOnly, Description("Stat a file or directory inside a user-consented folder on a connected PC.")]
    Task<ConnectedResourceEntry?> StatPathAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default);

    [Description("Request [PersonOnly] human approval to run a confined shell command on a connected PC. Returns status='approval_required' with a planId until approved by the person, or executes once approved.")]
    Task<RemotePcShellOutcome> RunConsoleCommandAsync(
        string command, string? rootLabel = null, int timeoutSeconds = 60, string? machineId = null,
        string? approvedPlanId = null, CancellationToken cancellationToken = default);

    [Description("Owner-consented on-demand active window inspection (foreground window title, process name, and optional downscaled PNG screenshot). Strictly refused unless ownerConsented is true.")]
    Task<ActiveWindowCaptureResult> CaptureActiveWindowAsync(
        bool includeImage = true, bool ownerConsented = false, string? machineId = null, CancellationToken cancellationToken = default);
}
