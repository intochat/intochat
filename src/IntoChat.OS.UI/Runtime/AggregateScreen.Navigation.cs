using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

public abstract partial class AggregateScreenBase<TState>
{
    [On]
    internal async Task HandleUiNavigateTo(UiNavigateTo signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var normalizedTransition = ViewTransition.Normalize(signal.Transition);
        ActiveTransition = normalizedTransition;
        LastRejection = null;

        if (this is not INavigatedToJsonTarget navTarget)
        {
            if (_attached) { await Store(State).ConfigureAwait(true); }
            return;
        }

        await NavigationDispatcher.InvokeJsonAsync(navTarget, signal.ArgsJson, signal.FromNeuron, normalizedTransition, signal.CorrelationId, cancellationToken, signal.Input)
            .ConfigureAwait(true);
    }

    [On]
    internal async Task HandleUiNavigateFrom(UiNavigateFrom signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var allowed = await TryNavigateFromAsync(new NavigationDeparture(signal.ToNeuron, signal.Route, signal.Force), cancellationToken).ConfigureAwait(true);
        if (!allowed)
        {
            throw new ActivationRefusedException(FormatDepartureRejectionReason(LastRejection));
        }
    }

    public async Task NavigateToAsync<TArgs>(NavigationArrival<TArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var normalizedTransition = ViewTransition.Normalize(arrival.Transition);
        var normalizedArrival = arrival with { Transition = normalizedTransition };
        ActiveTransition = normalizedTransition;
        LastRejection = null;

        if (this is INavigatedTo<TArgs> typedTarget)
        {
            await typedTarget.OnNavigatedTo(normalizedArrival, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (this is INavigatedToJsonTarget jsonTarget)
        {
            var argsJson = arrival.Args is null ? null : RuntimeProtocol.SerializeToElement(arrival.Args, typeof(TArgs)).GetRawText();
            await NavigationDispatcher.InvokeJsonAsync(jsonTarget, argsJson, arrival.FromNeuron, normalizedTransition, arrival.CorrelationId, cancellationToken)
                .ConfigureAwait(true);
        }
    }

    public Task NavigateToAsync<TArgs>(
        TArgs args,
        string? fromNeuron = null,
        string transition = ViewTransition.FadeThrough,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
        => NavigateToAsync(new NavigationArrival<TArgs>(args, fromNeuron, transition, correlationId), cancellationToken);

    public async Task<bool> TryNavigateFromAsync(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        if (this is not INavigatedFrom navigableFrom)
        {
            LastRejection = null;
            return true;
        }

        if (!await AllowDepartureAsync(navigableFrom, departure).ConfigureAwait(true))
        {
            return false;
        }

        LastRejection = null;
        await navigableFrom.OnNavigatedFrom(departure, cancellationToken).ConfigureAwait(true);
        return true;
    }

    private async Task<bool> AllowDepartureAsync(INavigatedFrom navigableFrom, NavigationDeparture departure)
    {
        if (departure.Force) { return true; }
        var guardRule = navigableFrom.CanNavigateFrom(departure);
        if (guardRule is null || Rules.Judge("navigate-from", guardRule) is not { } rejected)
        {
            return true;
        }

        LastRejection = rejected;
        if (_attached)
        {
            await PublishEphemeral(rejected).ConfigureAwait(true);
            await RefreshIfRejectionRenderedAsync().ConfigureAwait(true);
        }
        return false;
    }

    private async Task RefreshIfRejectionRenderedAsync()
    {
        var published = await Open().ConfigureAwait(true);
        if (published is null) { return; }
        var candidate = RuntimeProtocol.SerializeToElement(RenderDetached(State), typeof(View));
        if (candidate.GetRawText() != published.View.GetRawText())
        {
            await Store(State).ConfigureAwait(true);
        }
    }

    private static string FormatDepartureRejectionReason(Rejected? rejection)
    {
        var rule = rejection?.Rules is { Length: > 0 } rules && !string.IsNullOrWhiteSpace(rules[0]) ? rules[0] : "departure_refused";
        var message = rejection?.Messages is { Length: > 0 } messages && !string.IsNullOrWhiteSpace(messages[0])
            ? messages[0]
            : "Navigation departure refused by domain rule.";
        return $"Rule:{rule}: {message}";
    }
}
