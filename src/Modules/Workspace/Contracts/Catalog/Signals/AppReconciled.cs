namespace IntoChat.OS.Modules.Apps.Signals;

[IntoChat.OS.Signal("apps.app-reconciled")]
public sealed record AppReconciled(
    string Name,
    string From,
    string To) : DigitalBrain.Signal;
