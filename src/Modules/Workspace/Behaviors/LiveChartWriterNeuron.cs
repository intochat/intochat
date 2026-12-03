using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Workspace.Behaviors;

public sealed record LiveChartPoint(string Series, string Label, double Value, string? Annotation, DateTimeOffset RecordedAt);

/// <summary>
/// Reactive live chart writer neuron (<c>chart.live</c>) allowing C# behavior scripts
/// (such as an Elon X tracker) to append chart points at 0 LLM tokens per event.
/// </summary>
[Neuron("chart.live")]
internal sealed class LiveChartWriterNeuron : DigitalBrain.Neurons.Neuron, ILiveChartWriter
{
    private readonly ConcurrentQueue<LiveChartPoint> _points = new();

    public Task AppendPoint(string series, string label, double value, string? annotation = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        _points.Enqueue(new LiveChartPoint(series, label, value, annotation, DateTimeOffset.UtcNow));
        return Task.CompletedTask;
    }
}
