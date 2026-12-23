using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Neurons;

[SuppressMessage("Usage", "CA2263:Prefer generic overload when type is known", Justification = "State loader dispatches dynamically via TState.")]
public abstract class Neuron<TState> : Neuron, IStateInspectable where TState : class, new()
{
    protected TState State { get; private set; } = new();

    Task<System.Text.Json.JsonElement?> IStateInspectable.InspectState(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<System.Text.Json.JsonElement?>(Invocation.RuntimeProtocol.SerializeToElement(State, typeof(TState)));
    }

    internal virtual Task<TState?> LoadState() => Seat.Load<TState>();

    internal virtual Task StoreState(TState next, IReadOnlyList<Signal> signals) => Seat.Save(next, signals);

    internal override async Task Load()
        => State = await LoadState().ConfigureAwait(true) ?? new TState();

    protected async Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        await StoreState(next, []).ConfigureAwait(true);
        State = next;
        OnCommitted();
    }

    protected Task Save(TState next, Signal changed, Signal? acted = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Save(next, acted is null ? [changed] : [changed, acted]);
    }

    protected async Task Save(TState next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);
        if (signals.Count == 0) { throw new ArgumentException("A state change publishes at least one signal.", nameof(signals)); }
        if (signals.Any(signal => signal is null)) { throw new ArgumentException("A signal is null.", nameof(signals)); }
        var previous = State;
        State = next;
        try
        {
            await StoreState(next, signals).ConfigureAwait(true);
        }
        catch
        {
            State = previous;
            throw;
        }
        OnCommitted();
    }

    protected virtual void OnCommitted() { }
}
