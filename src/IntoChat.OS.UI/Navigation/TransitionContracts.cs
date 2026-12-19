using DigitalBrain;

namespace IntoChat.OS.UI;

public sealed record TransitionSpec(
    string Kind = ViewTransition.FadeThrough,
    int DurationMs = 220,
    string Curve = "ease-out-cubic",
    string? SharedElementKey = null);

[Signal(SignalAlias)]
public sealed record WindowMorphSignal(
    string SharedElementKey,
    string? SourceWindowId = null,
    string? TargetWindowId = null,
    TransitionSpec? Spec = null) : Signal
{
    public const string SignalAlias = "os.transition.morph";
}
