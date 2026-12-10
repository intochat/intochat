#pragma warning disable CA2263
namespace DigitalBrain.Neurons;

/// <summary>
/// A neuron with persisted state. State is immutable to user code: it changes through
/// <c>Save(next, changed)</c> or <c>Save(next, signals)</c>, which write the state and its signals as one journal
/// entry, or through <c>Store(next)</c>, which writes the state alone for a change no reaction caused.
/// <c>Publish</c> alone is for stateless reactions.
/// </summary>
/// <typeparam name="TState">An immutable state record with a parameterless constructor for the empty state.</typeparam>
public abstract class Neuron<TState> : Neuron, IStateInspectable where TState : class, new()
{
    /// <summary>The current state; loaded by the runtime before <c>OnActivate</c>.</summary>
    protected TState State { get; private set; } = new();

    Task<System.Text.Json.JsonElement?> IStateInspectable.InspectState(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<System.Text.Json.JsonElement?>(Invocation.PooledJson.Encode(State, typeof(TState)));
    }

    internal virtual Task<TState?> LoadState() => Seat.Load<TState>();

    internal virtual Task StoreState(TState next, IReadOnlyList<Signal> signals) => Seat.Save(next, signals);

    internal override async Task Load()
        => State = await LoadState().ConfigureAwait(true) ?? new TState();

    /// <summary>Stores <paramref name="next"/> without publishing any signals.</summary>
    protected async Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        await StoreState(next, []).ConfigureAwait(true);
        State = next;
        OnCommitted();
    }

    /// <summary>Saves <paramref name="next"/> with the signal that says what changed and, optionally, the signal that says what was acted on.</summary>
    protected Task Save(TState next, Signal changed, Signal? acted = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Save(next, acted is null ? [changed] : [changed, acted]);
    }

    /// <summary>Saves <paramref name="next"/> and publishes <paramref name="signals"/>, in order, as one journal entry.</summary>
    /// <exception cref="ArgumentException"><paramref name="signals"/> is empty or holds null.</exception>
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

    /// <summary>Runs after a save has succeeded, before the caller of Save resumes.</summary>
    protected virtual void OnCommitted() { }
}
