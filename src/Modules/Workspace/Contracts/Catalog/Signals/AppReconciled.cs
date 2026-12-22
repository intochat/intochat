namespace IntoChat.Modules.Apps.Signals;

[IntoChat.Signal("apps.app-reconciled")]
public sealed record AppReconciled(
    string Name,
    string From,
    string To) : DigitalBrain.Signal;
