using System.Text.Json.Serialization;

namespace IntoChat;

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

[GenerateSerializer, Alias("devices.hardware")]
public sealed record Hardware(
    [property: Id(0)] long RamBytes,
    [property: Id(1)] long VramBytes,
    [property: Id(2)] Accelerator[] Accelerators);
