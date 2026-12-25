namespace IntoChat.Apps.Signals;

[GenerateSerializer, Alias("apps.presentation-changed")]
[IntoChat.Signal("apps.presentation-changed")]
[IntoChat.EphemeralSignal]
public sealed record PresentationChanged(
    [property: Id(0)] string App,
    [property: Id(1)] long ProgramRevision,
    [property: Id(2)] long Revision) : DigitalBrain.Signal;
