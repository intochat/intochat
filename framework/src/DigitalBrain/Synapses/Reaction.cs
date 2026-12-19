namespace DigitalBrain;

public sealed record Reaction<TState>(TState Next, IReadOnlyList<Signal> Signals)
{
    public IReadOnlyList<Ask> Asks { get; init; } = [];

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Reaction<T>.Of is the specified factory; T is inferred from the first argument.")]
    public static Reaction<TState> Of(TState next, params Signal[] signals) => new(next, signals);

    public Reaction<TState> Ask(Ask ask) => this with { Asks = [.. Asks, ask] };

    public Reaction<TState> AskEach<T>(IEnumerable<T> items, Func<T, Ask> ask) => this with { Asks = [.. Asks, .. items.Select(ask)] };
}
