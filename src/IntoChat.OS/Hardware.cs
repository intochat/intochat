using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.OS;

[JsonConverter(typeof(JsonStringEnumConverter<Accelerator>))]
public enum Accelerator
{
    Cpu,
    Cuda,
    DirectML,
    Npu,
    Metal,
    Vulkan,
}

// What this machine offers local models; read by IHardwareProbe (IntoChat.OS.Host.Devices).
[GenerateSerializer, Alias("devices.hardware")]
public sealed record Hardware(
    [property: Id(0)] long RamBytes,
    [property: Id(1)] long VramBytes,
    [property: Id(2)] Accelerator[] Accelerators);
