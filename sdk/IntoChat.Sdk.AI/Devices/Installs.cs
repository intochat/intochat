using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<InstallState>))]
public enum InstallState { Available, Queued, Downloading, Verifying, Ready, Loaded, Failed, Cancelled, Paused }

[JsonConverter(typeof(JsonStringEnumConverter<DownloadLifecycleState>))]
public enum DownloadLifecycleState { Queued, Downloading, Paused, Verifying, Ready, Failed, Cancelled }

public static class DownloadLifecycleStates
{
    public static DownloadLifecycleState FromInstallState(InstallState state) => state switch
    {
        InstallState.Downloading => DownloadLifecycleState.Downloading,
        InstallState.Paused => DownloadLifecycleState.Paused,
        InstallState.Verifying => DownloadLifecycleState.Verifying,
        InstallState.Ready or InstallState.Loaded => DownloadLifecycleState.Ready,
        InstallState.Failed => DownloadLifecycleState.Failed,
        InstallState.Cancelled => DownloadLifecycleState.Cancelled,
        _ => DownloadLifecycleState.Queued,
    };
}

[GenerateSerializer, Alias("devices.install-progress")]
public sealed record InstallProgress(
    [property: Id(0)] ModelId Model, [property: Id(1)] InstallState State, [property: Id(2)] double Percent,
    [property: Id(3)] long Bytes, [property: Id(4)] long TotalBytes, [property: Id(5)] string? Error = null);

[GenerateSerializer, Alias("devices.install")]
public sealed record Install(
    [property: Id(0)] ModelId Model, [property: Id(1)] RuntimeId Runtime, [property: Id(2)] InstallState State,
    [property: Id(3)] double Percent, [property: Id(4)] long Bytes, [property: Id(5)] long TotalBytes,
    [property: Id(6)] string? Error, [property: Id(7)] ModelRole? SwitchWhenReady);

[Signal("devices.install-changed")]
public sealed record InstallChanged(ModelId Model, InstallState State, double Percent) : Signal;
