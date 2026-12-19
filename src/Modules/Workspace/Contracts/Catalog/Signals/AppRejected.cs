namespace IntoChat.OS.Modules.Apps.Signals;

[DigitalBrain.Signal("apps.app-rejected")]
public sealed record AppRejected(string Operation, Verdict Verdict) : DigitalBrain.Signal
{
    public string Rule => Verdict.Rule;
    public string Reason => Verdict.Reason;
}
