using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.MediaGallery;

[Signal("media.open")]
public sealed record MediaGalleryOpen(string? Path = null, string? Category = null, string? Input = null) : Signal;

[Signal("media.filter")]
public sealed record MediaGalleryFilter(string? Category = null) : Signal;

[Signal("media.search")]
public sealed record MediaGallerySearch(string? Value = null) : Signal;

[Signal("media.select")]
public sealed record MediaGallerySelect(string? Path = null) : Signal;

public sealed record MediaGalleryAssetEntry(
    string Path,
    string Name,
    string Category,
    string StudioId,
    string StudioTitle,
    string Provenance);

public static class MediaGalleryCategories
{
    public const string All = "All";
    public const string PhotosRaster = "Photos & Raster";
    public const string VectorsUi = "Vectors & UI";
    public const string VideoAudio = "Video & Audio";
    public const string ThreeDCad = "3D & CAD";
    public const string AiSpaceMedia = "AI & Space Media";

    public static readonly IReadOnlyList<string> Ordered =
        [All, PhotosRaster, VectorsUi, VideoAudio, ThreeDCad, AiSpaceMedia];

    public static bool IsValid(string? category)
        => !string.IsNullOrWhiteSpace(category) && Ordered.Contains(category.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) { return All; }
        var trimmed = category.Trim();
        return Ordered.FirstOrDefault(c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase)) ?? All;
    }

    public static (string Category, string StudioId, string StudioTitle)? ClassifyFile(string? fileNameOrPath)
    {
        var ext = string.IsNullOrWhiteSpace(fileNameOrPath) ? string.Empty : Path.GetExtension(fileNameOrPath).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) { return null; }

        var lowerPath = fileNameOrPath!.Replace('\\', '/').ToLowerInvariant();
        var isAiOrSpace = lowerPath.Contains("/spaces/", StringComparison.Ordinal)
            || lowerPath.Contains("/ai/", StringComparison.Ordinal)
            || lowerPath.Contains(".ai-gen.", StringComparison.Ordinal)
            || lowerPath.Contains("generated", StringComparison.Ordinal);

        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".psd" or ".avif" or ".gif" or ".tiff"
                => (isAiOrSpace ? AiSpaceMedia : PhotosRaster, "photocraft", "PhotoCraft"),
            ".dng" or ".cr2" or ".cr3" or ".nef" or ".arw" or ".raf"
                => (PhotosRaster, "lightcraft", "LightCraft"),
            ".svg" or ".ai" or ".eps" or ".vcproj"
                => (VectorsUi, "vectorcraft", "VectorCraft"),
            ".fig" or ".figcraft"
                => (VectorsUi, "figcraft", "FigCraft"),
            ".mp4" or ".mov" or ".fcproj" or ".mkv" or ".webm"
                => (isAiOrSpace ? AiSpaceMedia : VideoAudio, "filmcraft", "FilmCraft"),
            ".wav" or ".flac" or ".mp3" or ".ogg" or ".m4a" or ".scproj"
                => (VideoAudio, "soundcraft", "SoundCraft"),
            ".glb" or ".gltf" or ".blend" or ".obj" or ".fbx" or ".usdz"
                => (ThreeDCad, "solidcraft", "SolidCraft"),
            ".step" or ".stp" or ".iges" or ".igs" or ".dxf" or ".dwg" or ".stl"
                => (ThreeDCad, "cadcraft", "CADCraft"),
            ".tcproj" or ".hdr" or ".exr"
                => (ThreeDCad, "texturecraft", "TextureCraft"),
            ".mcproj" or ".sbsar"
                => (ThreeDCad, "materialcraft", "MaterialCraft"),
            _ => null,
        };
    }
}

public sealed record MediaGalleryState(
    string ActiveCategory,
    string SearchQuery,
    string? SelectedPath,
    MediaGalleryAssetEntry[] Items,
    string Status)
{
    public MediaGalleryState() : this(
        MediaGalleryCategories.All,
        string.Empty,
        null,
        [],
        "Gallery ready · Browse photos, vectors, video, 3D creations, and Space media.")
    { }

    [Invariant("ActiveCategory is one of the 6 Gallery media filters."), JsonIgnore]
    public bool ValidCategory => MediaGalleryCategories.IsValid(ActiveCategory);

    public static Rule SupportedCategoryRule(string? category) => Decision.Rule(
        "invalid_media_category",
        category,
        static c => !MediaGalleryCategories.IsValid(c),
        static c => $"'{c}' is not a supported Gallery filter.");

    public Decision<MediaGalleryState> SelectCategory(
        [Sample("All", "Photos & Raster", "Vectors & UI", "Video & Audio", "3D & CAD", "AI & Space Media", "Unknown")] string category)
    {
        if (Decision.Check("filter", SupportedCategoryRule(category)) is { } refusal) { return refusal; }
        var normalized = MediaGalleryCategories.Normalize(category);
        return Decision.Accept(this with
        {
            ActiveCategory = normalized,
            Status = $"Showing {normalized} creations.",
        });
    }
}
