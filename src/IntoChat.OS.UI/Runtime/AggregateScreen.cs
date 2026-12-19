using System.Reflection;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.UI;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScreenAttribute(string? alias = null) : Attribute
{
    public string? Alias { get; } = alias;
    public string? Title { get; init; }
    public string? Icon { get; init; }
    public string? Category { get; set; }
    public int Dock { get; init; } = -1;
    public AppLaunch Launch { get; init; } = AppLaunch.Windowed;
}

public abstract partial class AggregateScreenBase<TState> : Screen<TState> where TState : class, new()
{
    private bool _attached;

    public static IReadOnlyList<string> BuiltInSignalAliases { get; } =
    [
        UiInert.SignalAlias,
        UiNavigateTo.SignalAlias,
        UiNavigateFrom.SignalAlias,
    ];

    public Rejected? LastRejection { get; private set; }
    public string ActiveTransition { get; protected set; } = string.Empty;

    protected virtual string Title => ResolveDefaultTitle(GetType());

    protected sealed override View Render(TState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = NodeOwnerNormalizer.Normalize(RenderNodeCore(state), SafeOwnerAlias());
        if (normalized is AppShellNode { Transition.Length: 0 } shell && !string.IsNullOrEmpty(ActiveTransition))
        {
            normalized = shell with { Transition = ActiveTransition };
        }
        return new View(Title, normalized);
    }

    public Node PreviewNode(TState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return PreviewView(state).Root;
    }

    public View PreviewView(TState state) => RenderDetached(state);

    private protected abstract Node RenderNodeCore(TState state);

    [On]
    internal Task HandleUiInert(UiInert signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Task.CompletedTask;
    }

    protected async Task<bool> ApplyDecisionAsync(Decision<TState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused)
        {
            LastRejection = decision.Rejection;
            await PublishEphemeral(decision.Rejection).ConfigureAwait(true);
            await RefreshIfRejectionRenderedAsync().ConfigureAwait(true);
            return false;
        }

        LastRejection = null;
        if (decision.Events.Count > 0)
        {
            await Save(decision.Next, decision.Events).ConfigureAwait(true);
        }
        else
        {
            await Store(decision.Next).ConfigureAwait(true);
        }
        return true;
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _attached = true;
        return base.OnActivate(cancellationToken);
    }

    private string SafeOwnerAlias()
    {
        if (_attached) { return Alias; }
        var type = GetType();
        return type.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? type.GetCustomAttribute<ScreenAttribute>(inherit: false)?.Alias
            ?? type.Name.ToLowerInvariant();
    }

    private static string ResolveDefaultTitle(Type screenType)
    {
        if (screenType.GetCustomAttribute<ScreenAttribute>(inherit: false)?.Title is { Length: > 0 } explicitTitle)
        {
            return explicitTitle;
        }

        var raw = TrimScreenSuffix(screenType.Name);
        Span<char> chars = stackalloc char[raw.Length * 2];
        var len = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(raw[i - 1])) { chars[len++] = ' '; }
            chars[len++] = ch;
        }
        return new string(chars[..len]);
    }

    private static string TrimScreenSuffix(string raw)
    {
        if (raw.EndsWith("Screen", StringComparison.Ordinal) && raw.Length > 6) { return raw[..^6]; }
        if (raw.EndsWith("App", StringComparison.Ordinal) && raw.Length > 3) { return raw[..^3]; }
        return raw;
    }

    protected T? GetOptional<T>(string key, ILogger logger) where T : class
    {
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            return Get<T>(key);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "{Contract} ({Key}) is optional in standalone hosts.", typeof(T).Name, key);
            return null;
        }
    }

    protected async Task FollowOptionalAsync<TNeuron, TSignal>(string key, ILogger logger)
        where TNeuron : class
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            await Follow<TNeuron, TSignal>(key);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Following {Neuron} ({Key}) is optional in standalone hosts.", typeof(TNeuron).Name, key);
        }
    }

    protected BrainId? ResolveBrainId(Action<Exception>? onError = null)
    {
        if (!IsAttached) { return null; }
        try
        {
            return Id.Brain;
        }
        catch (InvalidOperationException error)
        {
            onError?.Invoke(error);
            return null;
        }
    }

    protected DateTimeOffset CurrentUtcNow(TimeProvider? overrideTime = null)
    {
        if (overrideTime is not null) { return overrideTime.GetUtcNow(); }
        if (!IsAttached) { return TimeProvider.System.GetUtcNow(); }
        try
        {
            return Context.Time.GetUtcNow();
        }
        catch (InvalidOperationException)
        {
            return TimeProvider.System.GetUtcNow();
        }
    }

    protected static bool MatchesNeuronSourceKey(string? sourceId, string expectedKey)
        => !string.IsNullOrEmpty(sourceId)
            && (string.Equals(sourceId, expectedKey, StringComparison.Ordinal)
                || sourceId.EndsWith("/" + expectedKey, StringComparison.Ordinal));
}

public abstract class AggregateScreen<TState> : AggregateScreenBase<TState> where TState : class, new()
{
    protected new abstract Node Render(TState state);
    private protected sealed override Node RenderNodeCore(TState state) => Render(state);
}
