using System.Diagnostics;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Workspace.Entities;

/// <summary>
/// Universal <see cref="IRasterCanvasEntity"/> router (<c>[EntityContract("entity.canvas.raster")]</c>)
/// dispatching image edits to PhotoCraft (<see cref="IArtCraftStudio"/>) and layer border/edge metrics
/// to deterministic <see cref="EntityPerceptionService"/> inspection (&lt; 1 ms).
/// </summary>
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
        var dot = normalized.LastIndexOf('.');
        var slash = normalized.LastIndexOf('/');
        var outputPath = (dot > slash ? normalized[..dot] : normalized) + ".edited.png";

        var studio = Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);
        var studioRes = await studio.EditDocument(
            app: "photocraft",
            documentPath: normalized,
            commandId: operation.Trim(),
            paramsJson: string.IsNullOrWhiteSpace(parametersJson) ? "{}" : parametersJson,
            outputPath: outputPath,
            ct: ct).ConfigureAwait(true);

        sw.Stop();
        return new RasterCanvasEditResult(
            OutputPath: studioRes.OutputDocument,
            Strategy: operation.Trim(),
            Width: metrics.Width,
            Height: metrics.Height,
            ElapsedMs: sw.Elapsed.TotalMilliseconds);
    }

    public Task<RasterLayerMetrics> ReadLayerMetricsAsync(string imagePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ct.ThrowIfCancellationRequested();

        var metrics = _perception.InspectImageMetrics(imagePath);
        return Task.FromResult(new RasterLayerMetrics(
            Width: metrics.Width,
            Height: metrics.Height,
            MeanBorderBrightness: metrics.MeanBorderBrightness,
            BorderUniformity: metrics.BorderUniformity,
            EdgeEnergy: metrics.EdgeEnergy));
    }
}
