using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI
{
    [GenerateSerializer, Immutable, Alias("ai.hardware-capability-profile")]
    public sealed record HardwareCapabilityProfile(
        [property: Id(0)] long RamBytes,
        [property: Id(1)] long VramBytes,
        [property: Id(2)] long FreeDiskBytes,
        [property: Id(3)] Accelerator[] Accelerators,
        [property: Id(4)] int RecommendedTier = 1,
        [property: Id(5)] bool IsOnBattery = false);
}

namespace IntoChat.Sdk.AI.Devices
{
    [JsonConverter(typeof(JsonStringEnumConverter<Fit>))]
    public enum Fit
    {
        Good = 0,
        Slow = 1,
        WontFit = 2,
    }
}
