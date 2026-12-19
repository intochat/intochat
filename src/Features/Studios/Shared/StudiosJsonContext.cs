using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Features.Studios.Shared;

public sealed record ExcalidrawElementDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("strokeColor")] string? StrokeColor = "#10b981",
    [property: JsonPropertyName("backgroundColor")] string? BackgroundColor = "#1e293b",
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("fromId")] string? FromId = null,
    [property: JsonPropertyName("toId")] string? ToId = null);

public sealed record ExcalidrawAppStateDto(
    [property: JsonPropertyName("viewBackgroundColor")] string ViewBackgroundColor,
    [property: JsonPropertyName("gridSize")] int GridSize);

public sealed record ExcalidrawDocumentDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("elements")] ExcalidrawElementDto[] Elements,
    [property: JsonPropertyName("appState")] ExcalidrawAppStateDto? AppState = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(ExcalidrawDocumentDto))]
[JsonSerializable(typeof(ExcalidrawElementDto))]
[JsonSerializable(typeof(ExcalidrawAppStateDto))]
internal sealed partial class StudiosJsonContext : JsonSerializerContext;
