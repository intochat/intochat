using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;

namespace DigitalBrain.Units;

internal sealed record UnitStep<TState>(TState State, PublishedView? View, bool Changed, IReadOnlyList<Signal> Signals) where TState : class
{
    public StoredUnit<TState> Stored => new(State, View);
}

internal enum ViewOutcome
{
    Stored,
    NotAView,
    DeclaresBy
}

internal sealed class UnitMachine<TState>(string alias, string neuron) where TState : class, new()
{
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Preserves instance state machine API.")]
    public UnitStep<TState> Start(StoredUnit<TState> stored) =>
        new(stored.State ?? new TState(), stored.View, Changed: false, Signals: []);

    public UnitStep<TState> Reacted(UnitStep<TState> step, Signal cause, object? result) => result switch
    {
        Reaction<TState> { Next: null } =>
            throw new InvalidOperationException($"A reaction of '{alias}' returned a Reaction with no next state."),
        Reaction<TState> said =>
            step with
            {
                State = said.Next,
                Changed = true,
                Signals = said.Signals.Count == 0 ? Silent(neuron, step, cause) : [.. step.Signals, .. said.Signals]
            },
        TState same when ReferenceEquals(same, step.State) => step,
        TState next =>
            step with { State = next, Changed = true, Signals = Silent(neuron, step, cause) },
        _ =>
            throw new InvalidOperationException(
                $"A reaction of '{alias}' returned {result?.GetType().FullName ?? "null"}, not {typeof(TState).Name} or Reaction<{typeof(TState).Name}>.")
    };

    public (UnitStep<TState> Step, ViewOutcome Outcome) Viewed(UnitStep<TState> step, object? result)
    {
        if (result is null || result.GetType().FullName != ViewNodes.ViewType) { return (step, ViewOutcome.NotAView); }
        var wire = PooledJson.Encode(result, result.GetType());
        if (ViewNodes.DeclaresBy(wire)) { return (step, ViewOutcome.DeclaresBy); }
        var view = new PublishedView(alias, (step.View?.Generation ?? 0) + 1, wire);
        return (step with { View = view, Signals = [.. step.Signals, new ViewChanged(alias, view.Generation)] }, ViewOutcome.Stored);
    }

    private static IReadOnlyList<Signal> Silent(string neuron, UnitStep<TState> step, Signal cause)
    {
        var changed = new StateChanged(neuron, SignalAliases.Of(cause));
        return step.Signals.Contains(changed) ? step.Signals : [.. step.Signals, changed];
    }
}
