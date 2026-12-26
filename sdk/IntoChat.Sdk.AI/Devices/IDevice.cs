using Orleans.Concurrency;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<Fit>))]
public enum Fit { Good, Slow, WontFit }

[GenerateSerializer, Alias("devices.device-model")]
public sealed record DeviceModel([property: Id(0)] ModelCard Card, [property: Id(1)] RuntimeId Runtime, [property: Id(2)] InstallState State, [property: Id(3)] Fit Fit);

[GenerateSerializer, Alias("devices.device-view")]
public sealed record DeviceView(
    [property: Id(0)] string MachineId, [property: Id(1)] Hardware Hardware, [property: Id(2)] RuntimeStatus[] Runtimes,
    [property: Id(3)] DeviceModel[] Models, [property: Id(4)] Install[] Queue);

[NeuronAlias("devices.device"), DefaultNeuronType("devices.device")]
public interface IDevice
{
    static string Key(string brainId, string machineId) => $"{brainId}/devices/{machineId}";
    [ReadOnly, AlwaysInterleave] Task<DeviceView> Read();
    Task Use(ModelRole role, ModelId model);
    Task Install(ModelId model);
    Task Pause(ModelId model);
    Task Resume(ModelId model);
    Task Cancel(ModelId model);
    Task Remove(ModelId model);
}

[NeuronAlias("devices.install-reports"), DefaultNeuronType("devices.device")]
public interface IDeviceInstallReports
{
    Task Report(InstallProgress progress);
}
