using IntoChat.Sdk.Sandbox.Apps;
namespace IntoChat.Sdk.Sandbox.Signals;

[GenerateSerializer, Alias("apps.app-reconciled")]
[IntoChat.Signal("apps.app-reconciled")]
public sealed record AppReconciled(
    [property: Id(0)] string Name,
    [property: Id(1)] string From,
    [property: Id(2)] string To) : DigitalBrain.Signal;
