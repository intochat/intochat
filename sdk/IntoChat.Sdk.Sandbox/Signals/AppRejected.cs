using IntoChat.Sdk.Sandbox.Apps;
namespace IntoChat.Sdk.Sandbox.Signals;

[GenerateSerializer, Alias("apps.app-rejected")]
[IntoChat.Signal("apps.app-rejected")]
public sealed record AppRejected(
    [property: Id(0)] string Operation,
    [property: Id(1)] Verdict Verdict) : DigitalBrain.Signal
{
    public string Rule => Verdict.Rule;
    public string Reason => Verdict.Reason;
}
