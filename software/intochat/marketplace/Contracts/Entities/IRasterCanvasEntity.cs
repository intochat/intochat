using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Contracts.Entities;

[GenerateSerializer, Alias("workspace.entity.canvas-edit-result")]
public sealed record RasterCanvasEditResult(
    [property: Id(0)] string OutputPath,
    [property: Id(1)] string Strategy,
    [property: Id(2)] int Width,
    [property: Id(3)] int Height,
    [property: Id(4)] double ElapsedMs)
{
    public RasterCanvasEditResult() : this("", "", 0, 0, 0d) { }
}

[GenerateSerializer, Alias("workspace.entity.canvas-layer-metrics")]
public sealed record RasterLayerMetrics(
    [property: Id(0)] int Width,
    [property: Id(1)] int Height,
    [property: Id(2)] double MeanBorderBrightness,
    [property: Id(3)] double BorderUniformity,
    [property: Id(4)] double EdgeEnergy)
{
    public RasterLayerMetrics() : this(0, 0, 0d, 0d, 0d) { }
}

[EntityContract("entity.canvas.raster")]
[NeuronAlias("workspace.entity.canvas"), DefaultNeuronType("workspace.entity.canvas"), DefaultNeuronKey(DefaultKey)]
[Description("Universal raster canvas entity facade for editing images and inspecting layer border/edge metrics.")]
public interface IRasterCanvasEntity
{
    const string DefaultKey = "main";

    [Description("Edit an image document using the requested operation and parameters.")]
    Task<RasterCanvasEditResult> EditDocumentAsync(
        string imagePath,
        string operation,
        string? parametersJson = null,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("Inspect raster layer dimensions and border/edge metrics for an image document.")]
    Task<RasterLayerMetrics> ReadLayerMetricsAsync(
        string imagePath,
        CancellationToken ct = default);
}
