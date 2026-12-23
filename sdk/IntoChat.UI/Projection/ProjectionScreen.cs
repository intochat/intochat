using System.Runtime.CompilerServices;

namespace IntoChat.UI;

public sealed record ViewPublished(NeuronId Screen, string Title, UiNode Root) : Signal;

public abstract class ProjectionScreen<TState>(NeuronId id) : INeuron where TState : class, new()
{
    public NeuronId Id { get; } = id;

    protected TState State { get; private set; } = new();

    protected abstract string Title { get; }

    protected abstract UiNode Render(TState state);

    protected abstract Decision<TState> Decide(TState state, Signal signal);

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var decision = Decide(State, signals.Span[i]);
            if (decision.IsRefused)
            {
                yield return decision.Rejection;
                continue;
            }

            State = decision.Next;
            foreach (var ev in decision.Events)
            {
                yield return ev;
            }

            yield return new ViewPublished(Id, Title, Render(State));
        }

        await Task.CompletedTask;
    }
}
