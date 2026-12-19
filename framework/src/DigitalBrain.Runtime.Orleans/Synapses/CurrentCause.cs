using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Capabilities.Compute;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Synapses;

internal static class CurrentCause
{
    public const string TraceKey = "digitalbrain.cause.trace";

    public const string CausationKey = "digitalbrain.cause.id";

    private static readonly AsyncLocal<(string TraceId, string CausationId)?> Current = new();

    private static readonly AsyncLocal<string?> Fresh = new();

    public static Scope Open(JournaledSignal cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        var previous = Current.Value;
        var previousTrace = RequestContext.Get(TraceKey);
        var previousCausation = RequestContext.Get(CausationKey);
        var traceId = cause.TraceId ?? Inherited().TraceId;
        var causationId = Causation.Address(cause.Publisher, cause.Sequence);
        Current.Value = (traceId, causationId);
        RequestContext.Set(TraceKey, traceId);
        RequestContext.Set(CausationKey, causationId);
        return new Scope(previous, previousTrace, previousCausation);
    }

    public static (string TraceId, string? CausationId) Stamp()
        => Current.Value is { } cause ? cause : Inherited();

    private static (string TraceId, string? CausationId) Inherited()
        => RequestContext.Get(TraceKey) is string trace
            ? (trace, RequestContext.Get(CausationKey) as string)
            : (TraceContext.Current?.TraceId ?? (Fresh.Value ??= Guid.NewGuid().ToString("N")), null);

    public readonly struct Scope((string, string)? previous, object? previousTrace, object? previousCausation) : IDisposable
    {
        public void Dispose()
        {
            Current.Value = previous;
            Restore(TraceKey, previousTrace);
            Restore(CausationKey, previousCausation);
        }

        private static void Restore(string key, object? value)
        {
            if (value is null) { RequestContext.Remove(key); }
            else { RequestContext.Set(key, value); }
        }
    }
}
