using DigitalBrain.Neurons;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DigitalBrain.Signals.Watch;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class SignalDeliveries
{
    private static readonly ConditionalWeakTable<object, object> Skipped = [];

    public static void Skip(object signal) => Skipped.AddOrUpdate(signal, Skipped);

    public static bool WasSkipped(object signal) => Skipped.TryGetValue(signal, out _);
}
