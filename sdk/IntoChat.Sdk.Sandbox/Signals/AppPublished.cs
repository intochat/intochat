using IntoChat.Sdk.Sandbox.Apps;
namespace IntoChat.Sdk.Sandbox.Signals;

[GenerateSerializer, Alias("apps.app-published")]
[IntoChat.Signal("apps.app-published")]
public sealed record AppPublished(
    [property: Id(0)] string Name,
    [property: Id(1)] string Version) : DigitalBrain.Signal;
