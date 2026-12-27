using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;
using Orleans.Concurrency;

namespace ArtCraft.Software.Suite.Contracts;

[GenerateSerializer, Immutable, Alias("artcraft.studio.descriptor")]
public sealed record ArtCraftStudioDescriptor(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string Subtitle,
    [property: Id(3)] string Category,
    [property: Id(4)] string AccentColor,
    [property: Id(5)] string CliBinary,
    [property: Id(6)] string DefaultTool,
    [property: Id(7)] string[] SupportedExtensions,
    [property: Id(8)] bool HasUpstreamMcp = true);

[GenerateSerializer, Immutable, Alias("artcraft.studio.tool-result")]
public sealed record StudioToolResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string StudioId,
    [property: Id(2)] string Tool,
    [property: Id(3)] StorageRef OutputDocument,
    [property: Id(4)] long Revision,
    [property: Id(5)] string PayloadJson);

[GenerateSerializer, Immutable, Alias("artcraft.studio.snapshot")]
public sealed record StudioSnapshot(
    [property: Id(0)] string StudioId,
    [property: Id(1)] StorageRef? ActiveDocument,
    [property: Id(2)] long Revision,
    [property: Id(3)] DateTimeOffset UpdatedAtUtc,
    [property: Id(4)] int RollbackCount);

[GenerateSerializer, Signal("artcraft.studio.document-updated")]
public sealed record StudioDocumentUpdated(
    [property: Id(0)] string StudioId,
    [property: Id(1)] StorageRef InputDocument,
    [property: Id(2)] StorageRef OutputDocument,
    [property: Id(3)] long Revision) : Signal;

[GenerateSerializer, Immutable, Alias("artcraft.studio.save-result")]
public sealed record StudioSaveResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string StudioId,
    [property: Id(2)] string FilePath,
    [property: Id(3)] long BytesWritten,
    [property: Id(4)] string? RollbackCid,
    [property: Id(5)] long Revision,
    [property: Id(6)] string? SaveId = null);

[NeuronAlias("app.artcraft"), DefaultNeuronType("app.artcraft")]
public interface IArtCraftHubScreen : IScreen
{
    Task RecordRecentFileAsync(string studioId, string filePath, string statusLabel = "Saved via craft-web-host");
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IArtCraftStudio : INeuron
{
    const string TypeName = "artcraft.studio";

    Task<StudioSnapshot> OpenDocumentAsync(StorageRef documentRef, CancellationToken ct = default);

    Task<StudioSaveResult> SaveLeasedDocumentAsync(
        string filePath,
        byte[] bytes,
        string? saveId = null,
        bool saveAs = false,
        CancellationToken ct = default);

    Task<StudioToolResult> InvokeToolAsync(
        string tool,
        StorageRef documentRef,
        string paramsJson = "{}",
        CancellationToken ct = default);

    [ReadOnly]
    Task<StudioSnapshot> ReadStateAsync(CancellationToken ct = default);
}

internal static class ArtCraftCatalog
{
    public static readonly IReadOnlyList<ArtCraftStudioDescriptor> All =
    [
        new("artcraft", "ArtCraft", "Unified Creative Suite & Launcher", "Studio", "#6366F1", "craft-cli", "suite.inspect", [".craft"], HasUpstreamMcp: false),
        new("photocraft", "PhotoCraft", "Layered Raster & Photo Studio", "Studio", "#06B6D4", "photocraft-cli", "layer.removeBackground", [".png", ".jpg", ".jpeg", ".webp", ".psd"]),
        new("filmcraft", "FilmCraft", "Non-Linear Video Editor", "Studio", "#8B5CF6", "filmcraft-cli", "timeline.razor", [".mp4", ".mov", ".fcproj", ".mkv", ".webm"]),
        new("vectorcraft", "VectorCraft", "Vector Illustration & Bézier Studio", "Studio", "#F59E0B", "vectorcraft-cli", "path.booleanUnion", [".svg", ".ai", ".eps", ".vcproj"]),
        new("lightcraft", "LightCraft", "RAW Photo Development & Grading", "Studio", "#38BDF8", "lightcraft-cli", "develop.autoTone", [".dng", ".cr2", ".cr3", ".nef", ".arw"]),
        new("effectcraft", "EffectCraft", "Motion Graphics & VFX Compositor", "Studio", "#A855F7", "effectcraft-cli", "comp.renderPreview", [".ecproj", ".exr", ".lottie"]),
        new("designcraft", "DesignCraft", "Page Layout & Desktop Publishing", "Studio", "#EC4899", "designcraft-cli", "layout.preflightExport", [".dcproj", ".idml"]),
        new("pdfcraft", "PdfCraft", "PDF Editor, Organizer & Redactor", "Workspace", "#EF4444", "pdfcraft-cli", "pdf.optimizeAndOcr", [".pdf"]),
        new("wordcraft", "WordCraft", "Clean-Room Document & Word Processor", "Workspace", "#2563EB", "wordcraft-cli", "document.formatStyles", [".docx", ".doc", ".odt", ".rtf"]),
        new("soundcraft", "SoundCraft", "Digital Audio Workstation & Mastering", "Studio", "#10B981", "soundcraft-cli", "audio.masterLufs", [".wav", ".flac", ".mp3", ".ogg", ".scproj"]),
        new("deckcraft", "DeckCraft", "Presentation & Slide Design Studio", "Workspace", "#F97316", "deckcraft-cli", "deck.applyMasterTheme", [".pptx", ".ppt", ".odp", ".key"]),
        new("cadcraft", "CADCraft", "Parametric 2D/3D CAD & Drafting", "Studio", "#0EA5E9", "cadcraft-cli", "cad.tessellateMesh", [".step", ".stp", ".dxf", ".stl"]),
        new("gridcraft", "GridCraft", "High-Performance Spreadsheet & Pivot Engine", "Workspace", "#16A34A", "gridcraft-cli", "sheet.recalculate", [".csv", ".xlsx", ".xls", ".ods", ".tsv"]),
        new("figcraft", "FigCraft", "Collaborative Interface & UX Prototyping", "Studio", "#F43F5E", "figcraft-cli", "design.exportTokens", [".fig", ".figcraft", ".svg", ".png"]),
        new("texturecraft", "TextureCraft", "3D PBR Texture Painting Studio", "Studio", "#D97706", "texturecraft-cli", "texture.bakeAndExportPbr", [".tcproj", ".hdr", ".exr"]),
        new("materialcraft", "MaterialCraft", "Procedural PBR Material Graph Authoring", "Studio", "#EA580C", "materialcraft-cli", "material.evaluateGraph", [".mcproj", ".sbsar"]),
        new("solidcraft", "SolidCraft", "3D Polygonal Modeling, Sculpting & Scene Studio", "Studio", "#14B8A6", "solidcraft-cli", "scene.subdivideAndExportGltf", [".glb", ".gltf", ".obj", ".fbx", ".usdz"], HasUpstreamMcp: false),
        new("sculta", "Sculta", "Headless B-Rep 3D CAD & Live glTF Viewport", "Studio", "#22D3EE", "sculta-cli", "sculta.generateGlb", [".sculta", ".glb", ".gltf", ".step"], HasUpstreamMcp: false),
    ];

    public static bool IsArtCraftStudio(string? studioId)
        => !string.IsNullOrWhiteSpace(studioId)
           && All.Any(s => string.Equals(s.Id, studioId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static ArtCraftStudioDescriptor? Find(string? studioId)
        => string.IsNullOrWhiteSpace(studioId)
            ? null
            : All.FirstOrDefault(s => string.Equals(s.Id, studioId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static ArtCraftStudioDescriptor? FindByExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var ext = Path.GetExtension(path.Trim());
        if (string.IsNullOrEmpty(ext))
        {
            return null;
        }

        return All.FirstOrDefault(s => s.SupportedExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)));
    }
}
