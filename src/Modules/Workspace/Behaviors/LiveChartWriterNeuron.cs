using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Modules.Apps.Behaviors;

/// <summary>
/// Reactive live chart writer neuron (<c>chart.live</c>) allowing C# behavior scripts
/// (such as an Elon X tracker) to append chart points into persisted <c>control.liveChart</c> state
/// at 0 LLM tokens per event.
/// </summary>
[Neuron("chart.live")]
internal sealed class LiveChartWriterNeuron : DigitalBrain.Neurons.Neuron, ILiveChartWriter
{
    public Task AppendPoint(string series, string label, double value, string? annotation = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        var chartId = new NeuronId(Id.Brain, "control.liveChart", series.Trim());
        var point = new LivePoint(annotation ?? Guid.NewGuid().ToString("N"), label.Trim(), value);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(new Append(point), IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.Append);
        return Brain.Get<IScreen>(chartId).Dispatch(new Command(".", "control.append", payload));
    }
}
