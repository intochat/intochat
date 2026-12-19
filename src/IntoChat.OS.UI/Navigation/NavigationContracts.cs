using System.Diagnostics.CodeAnalysis;
using DigitalBrain;
using DigitalBrain.Rules;

namespace IntoChat.OS.UI;

public static class ViewTransition
{
    public const string None = "none";
    public const string FadeThrough = "fade-through";
    public const string SharedAxisX = "shared-axis-x";
    public const string SharedAxisZ = "shared-axis-z";
    public const string CameraFlyTo = "camera-fly-to";
    public const string HeroMorph = "hero-morph";

    public static bool IsValid(string? transition)
        => string.IsNullOrEmpty(transition)
            || transition is None or FadeThrough or SharedAxisX or SharedAxisZ or CameraFlyTo or HeroMorph;

    public static string Normalize(string? transition)
    {
        if (string.IsNullOrWhiteSpace(transition)) { return None; }
        return transition.Trim() switch
        {
            None => None,
            FadeThrough => FadeThrough,
            SharedAxisX => SharedAxisX,
            SharedAxisZ => SharedAxisZ,
            CameraFlyTo => CameraFlyTo,
            HeroMorph => HeroMorph,
            _ => FadeThrough,
        };
    }
}

public sealed record NavigationArrival<TArgs>(
    TArgs Args,
    string? FromNeuron = null,
    string Transition = ViewTransition.FadeThrough,
    string? CorrelationId = null);

public sealed record NavigationDeparture(
    string? ToNeuron,
    string? Route = null,
    bool Force = false);

public interface INavigatedToJsonTarget
{
    Type NavigationArgsType
    {
        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)]
        get;
    }

    Task DispatchNavigationJsonAsync(
        object? argsValue,
        string? fromNeuron,
        string transition,
        string? correlationId,
        CancellationToken cancellationToken);
}

public interface INavigatedTo<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TArgs> : INavigatedToJsonTarget
{
    Type INavigatedToJsonTarget.NavigationArgsType
    {
        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)]
        get => typeof(TArgs);
    }

    Task INavigatedToJsonTarget.DispatchNavigationJsonAsync(
        object? argsValue,
        string? fromNeuron,
        string transition,
        string? correlationId,
        CancellationToken cancellationToken)
        => OnNavigatedTo(new NavigationArrival<TArgs>((TArgs)argsValue!, fromNeuron, transition, correlationId), cancellationToken);

    Task OnNavigatedTo(NavigationArrival<TArgs> arrival, CancellationToken cancellationToken = default);
}

public interface INavigatedFrom
{
    Rule CanNavigateFrom(NavigationDeparture departure);
    Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default);
}

public interface IScreenRoute<out TSelf> where TSelf : IScreenRoute<TSelf>
{
    static abstract TSelf FromInput(string input);
}

[Signal(SignalAlias)]
public sealed record UiNavigateTo(
    string? ArgsJson = null,
    string? FromNeuron = null,
    string Transition = ViewTransition.FadeThrough,
    string? CorrelationId = null,
    string? Input = null) : Signal
{
    public const string SignalAlias = "ui.navigate-to";
}

[Signal(SignalAlias)]
public sealed record UiNavigateFrom(
    string? ToNeuron = null,
    string? Route = null,
    bool Force = false) : Signal
{
    public const string SignalAlias = "ui.navigate-from";
}

public interface INavigation
{
    Task NavigateToAsync(string targetUri, string? fromNeuron = null, string transition = ViewTransition.FadeThrough, CancellationToken cancellationToken = default);
    Task<bool> NavigateBackAsync(bool force = false, CancellationToken cancellationToken = default);
    Task OpenInSplitAsync(string leftAppId, string rightAppId, double ratio = 0.5, CancellationToken cancellationToken = default);
    Task FocusWindowAsync(string windowOrAppId, CancellationToken cancellationToken = default);
}

[Signal(SignalAlias)]
public sealed record NavigateToSignal(string TargetUri, string? FromNeuron = null, string Transition = ViewTransition.FadeThrough) : Signal
{
    public const string SignalAlias = "os.nav.to";
}

[Signal(SignalAlias)]
public sealed record NavigateBackSignal(bool Force = false) : Signal
{
    public const string SignalAlias = "os.nav.back";
}

[Signal(SignalAlias)]
public sealed record OpenInSplitSignal(string LeftAppId, string RightAppId, double Ratio = 0.5) : Signal
{
    public const string SignalAlias = "os.nav.split";
}

[Signal(SignalAlias)]
public sealed record FocusWindowSignal(string WindowOrAppId) : Signal
{
    public const string SignalAlias = "os.nav.focus";
}

[Signal(SignalAlias)]
public sealed record DeepLinkRequestedSignal(string Uri, string? SourceAppId = null) : Signal
{
    public const string SignalAlias = "os.nav.deeplink";
}
