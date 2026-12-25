namespace IntoChat.Apps.Signals;

[GenerateSerializer, Alias("apps.app-requested")]
[IntoChat.Signal("apps.app-requested")]
[IntoChat.EphemeralSignal]
public sealed record AppRequested(
    [property: Id(0)] string Operation,
    [property: Id(1)] string Input,
    [property: Id(2)] Guid RequestId) : DigitalBrain.Signal;
