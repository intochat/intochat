using DigitalBrain;

namespace IntoChat.OS.UI;

/// <summary>
/// Declarative transition configuration for view and window transitions.
/// </summary>
/// <param name="Kind">Canonical <see cref="ViewTransition"/> token.</param>
/// <param name="DurationMs">Nominal duration in milliseconds (collapsed to 0 when reduced motion is active).</param>
/// <param name="Curve">Easing curve token (<c>"ease-out-cubic"</c>, <c>"ease"</c>, <c>"spring"</c>).</param>
/// <param name="SharedElementKey">Optional hero/morph shared element key for <see cref="ViewTransition.HeroMorph"/>.</param>
public sealed record TransitionSpec(
    string Kind = ViewTransition.FadeThrough,
    int DurationMs = 220,
    string Curve = "ease-out-cubic",
    string? SharedElementKey = null);

/// <summary>
/// Signal requesting a hero/morph transition between two windows or surfaces sharing <paramref name="SharedElementKey"/>.
/// </summary>
[Signal(SignalAlias)]
public sealed record WindowMorphSignal(
    string SharedElementKey,
    string? SourceWindowId = null,
    string? TargetWindowId = null,
    TransitionSpec? Spec = null) : Signal
{
    /// <summary>Canonical signal alias.</summary>
    public const string SignalAlias = "os.transition.morph";
}
