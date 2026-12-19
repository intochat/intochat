using DigitalBrain.Kernel;

namespace IntoChat.OS.Host.Kernel;

[GenerateSerializer, Alias("kernel.feature")]
public sealed record Feature([property: Id(0)] string Name, [property: Id(1)] string Version, [property: Id(2)] string Owner)
{
    public string Provider => $"feature:{Owner}/{Name}";
}
