using System.Diagnostics;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Workspace.Entities;

[Neuron("workspace.entity.canvas"), StatelessNeuron]
internal sealed class RasterCanvasEntityRouterNeuron(EntityPerceptionService? perception = null)
    : Neuron, IRasterCanvasEntity
{
    private readonly EntityPerceptionService _perception = perception ?? new EntityPerceptionService();

    public async Task<RasterCanvasEditResult> EditDocumentAsync(
        string imagePath,
        string operation,
        string? parametersJson = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        var sw = Stopwatch.StartNew();
        var metrics = _perception.InspectImageMetrics(imagePath);
        var normalized = imagePath.Trim().Replace('\\', '/');
        var outputPath = BuildEditedPath(normalized);
        var studio = Get<IArtCraftStudio>(new DigitalBrain.NeuronId(Id.Brain, DigitalBrain.Contracts.DefaultNeuronTypeAttribute.Of(typeof(IArtCraftStudio)) ?? "artcraft.studio", IArtCraftStudio.StudioKey));
        var studioRes = await studio.EditDocument(
            app: "photocraft",
            documentPath: normalized,
            commandId: operation.Trim(),
            paramsJson: string.IsNullOrWhiteSpace(parametersJson) ? "{}" : parametersJson,
            outputPath: outputPath,
            ct: ct).ConfigureAwait(true);
        sw.Stop();
        return new RasterCanvasEditResult(studioRes.OutputDocument, operation.Trim(), metrics.Width, metrics.Height, sw.Elapsed.TotalMilliseconds);
    }

    public Task<RasterLayerMetrics> ReadLayerMetricsAsync(string imagePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ct.ThrowIfCancellationRequested();
        var metrics = _perception.InspectImageMetrics(imagePath);
        return Task.FromResult(new RasterLayerMetrics(
            metrics.Width, metrics.Height, metrics.MeanBorderBrightness, metrics.BorderUniformity, metrics.EdgeEnergy));
    }

    private static string BuildEditedPath(string normalized)
    {
        var dot = normalized.LastIndexOf('.');
        var slash = normalized.LastIndexOf('/');
        return (dot > slash ? normalized[..dot] : normalized) + ".edited.png";
    }
}
