using DigitalBrain.Capabilities.Compute;

namespace DigitalBrain.Testing;

internal static class TestCause
{
    private static readonly AsyncLocal<(string TraceId, string CausationId)?> Current = new();
    private static readonly AsyncLocal<string?> Fresh = new();

    public static void Enter(NeuronId publisher, long sequence, string? traceId)
        => Current.Value = (traceId ?? Request() ?? Fresh.Value ?? Guid.NewGuid().ToString("N"), Causation.Address(publisher, sequence));

    public static (string TraceId, string? CausationId) Stamp()
        => Current.Value is { } cause ? cause : (Request() ?? (Fresh.Value ??= Guid.NewGuid().ToString("N")), null);

    private static string? Request() => TraceContext.Current?.TraceId;
}
