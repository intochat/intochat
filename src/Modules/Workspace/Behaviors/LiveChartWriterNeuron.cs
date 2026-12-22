using DigitalBrain;
using IntoChat.OS.UI;
using IntoChat.OS.UI.Commands;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Apps.Behaviors;

[Neuron("chart.live")]
internal sealed class LiveChartWriterNeuron : IntoChat.OS.Neurons.Neuron, ILiveChartWriter
{
    public Task AppendPoint(string series, string label, double value, string? annotation = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var chartId = new NeuronId(Id.Brain, "control.liveChart", series.Trim());
        var point = new LivePoint(annotation ?? Guid.NewGuid().ToString("N"), label.Trim(), value);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(new Append(point), WorkspacePascalJsonContext.Default.Append);
        return Brain.Get<IScreen>(chartId).Dispatch(new Command(".", "control.append", payload));
    }
}
