using IntoChat.Sdk.Sandbox.Apps;
namespace IntoChat.Sdk.Sandbox.Signals;

[GenerateSerializer, Alias("apps.app-changed2")]
[IntoChat.Signal("apps.app-changed2")]
public sealed record AppChanged(
    [property: Id(0)] string Name,
    [property: Id(1)] string Version,
    [property: Id(2)] AppStatus Status) : DigitalBrain.Signal;
