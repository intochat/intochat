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

    Task<StudioSaveResult> RecordLeasedSaveAsync(
        string filePath,
        long bytesWritten,
        string contentCid,
        string? rollbackCid = null,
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
    public const string DefaultMountRoot = "/workspaces";

    public static readonly IReadOnlyList<ArtCraftStudioDescriptor> All =
    [
        new("artcraft", "ArtCraft", "Unified Creative Suite & Launcher", "Studio", "indigo", "craft-cli", "suite.inspect", [".craft"], HasUpstreamMcp: false),
        new("photocraft", "PhotoCraft", "Layered Raster & Photo Studio", "Studio", "cyan", "photocraft-cli", "layer.removeBackground", [".png", ".jpg", ".jpeg", ".webp", ".psd"]),
        new("filmcraft", "FilmCraft", "Non-Linear Video Editor", "Studio", "purple", "filmcraft-cli", "timeline.razor", [".mp4", ".mov", ".fcproj", ".mkv", ".webm"]),
        new("vectorcraft", "VectorCraft", "Vector Illustration & Bézier Studio", "Studio", "amber", "vectorcraft-cli", "path.booleanUnion", [".svg", ".ai", ".eps", ".vcproj"]),
        new("lightcraft", "LightCraft", "RAW Photo Development & Grading", "Studio", "cyan", "lightcraft-cli", "develop.autoTone", [".dng", ".cr2", ".cr3", ".nef", ".arw"]),
        new("effectcraft", "EffectCraft", "Motion Graphics & VFX Compositor", "Studio", "purple", "effectcraft-cli", "comp.renderPreview", [".ecproj", ".exr", ".lottie"]),
        new("designcraft", "DesignCraft", "Page Layout & Desktop Publishing", "Studio", "pink", "designcraft-cli", "layout.preflightExport", [".dcproj", ".idml"]),
        new("pdfcraft", "PdfCraft", "PDF Editor, Organizer & Redactor", "Workspace", "red", "pdfcraft-cli", "pdf.optimizeAndOcr", [".pdf"]),
        new("wordcraft", "WordCraft", "Clean-Room Document & Word Processor", "Workspace", "blue", "wordcraft-cli", "document.formatStyles", [".docx", ".doc", ".odt", ".rtf"]),
        new("soundcraft", "SoundCraft", "Digital Audio Workstation & Mastering", "Studio", "green", "soundcraft-cli", "audio.masterLufs", [".wav", ".flac", ".mp3", ".ogg", ".scproj"]),
        new("deckcraft", "DeckCraft", "Presentation & Slide Design Studio", "Workspace", "orange", "deckcraft-cli", "deck.applyMasterTheme", [".pptx", ".ppt", ".odp", ".key"]),
        new("cadcraft", "CADCraft", "Parametric 2D/3D CAD & Drafting", "Studio", "cyan", "cadcraft-cli", "cad.tessellateMesh", [".step", ".stp", ".dxf", ".stl"]),
        new("gridcraft", "GridCraft", "High-Performance Spreadsheet & Pivot Engine", "Workspace", "green", "gridcraft-cli", "sheet.recalculate", [".csv", ".xlsx", ".xls", ".ods", ".tsv"]),
        new("figcraft", "FigCraft", "Collaborative Interface & UX Prototyping", "Studio", "rose", "figcraft-cli", "design.exportTokens", [".fig", ".figcraft", ".svg", ".png"]),
        new("texturecraft", "TextureCraft", "3D PBR Texture Painting Studio", "Studio", "amber", "texturecraft-cli", "texture.bakeAndExportPbr", [".tcproj", ".hdr", ".exr"]),
        new("materialcraft", "MaterialCraft", "Procedural PBR Material Graph Authoring", "Studio", "orange", "materialcraft-cli", "material.evaluateGraph", [".mcproj", ".sbsar"]),
        new("solidcraft", "SolidCraft", "3D Polygonal Modeling, Sculpting & Scene Studio", "Studio", "teal", "solidcraft-cli", "scene.subdivideAndExportGltf", [".glb", ".gltf", ".obj", ".fbx", ".usdz"], HasUpstreamMcp: false),
        new("sculta", "Sculta", "Headless B-Rep 3D CAD & Live glTF Viewport", "Studio", "cyan", "sculta-cli", "sculta.generateGlb", [".sculta", ".glb", ".gltf", ".step"], HasUpstreamMcp: false),
    ];

    public static bool IsArtCraftStudio(string? studioId)
        => Find(studioId) is not null;

    public static ArtCraftStudioDescriptor? Find(string? studioId)
    {
        if (string.IsNullOrWhiteSpace(studioId))
        {
            return null;
        }

        var normalized = studioId.Trim().ToLowerInvariant() switch
        {
            "videocraft" => "filmcraft",
            var id => id,
        };
        return All.FirstOrDefault(s => string.Equals(s.Id, normalized, StringComparison.OrdinalIgnoreCase));
    }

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

    public static string NormalizeRelativePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return string.Empty;
        }

        if (rawPath.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("The path is not valid.", nameof(rawPath));
        }

        var cleaned = rawPath.Trim().Replace('\\', '/');
        if (cleaned.StartsWith("storage://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = cleaned["storage://".Length..];
            var slash = rest.IndexOf('/');
            cleaned = slash >= 0 ? rest[(slash + 1)..] : string.Empty;
        }

        cleaned = cleaned.TrimStart('/');
        if (cleaned.StartsWith("work/", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned["work/".Length..];
        }
        else if (string.Equals(cleaned, "work", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = string.Empty;
        }

        cleaned = cleaned.Trim('/');
        if (cleaned.Length == 0)
        {
            return string.Empty;
        }

        var segments = cleaned.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg is "." or ".." || seg.Contains(':', StringComparison.Ordinal))
            {
                throw new ArgumentException($"Workspace path '{rawPath}' contains an invalid segment.", nameof(rawPath));
            }
        }

        if (segments[0] is "local" or "drive" or "workspaces")
        {
            throw new ArgumentException($"'/{segments[0]}' is not a valid workspace path.", nameof(rawPath));
        }

        return string.Join('/', segments);
    }

    public static string ToStoredPath(string relative)
        => string.IsNullOrEmpty(relative) ? "/work" : $"/work/{relative}";

    public static string ToContainerPath(BrainId brain, string relative, string? mountRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(mountRoot)
            ? DefaultMountRoot
            : mountRoot.Trim().Replace('\\', '/').TrimEnd('/');
        return string.IsNullOrEmpty(relative)
            ? $"{root}/brains/{brain.Value}/workspace"
            : $"{root}/brains/{brain.Value}/workspace/{relative}";
    }

    public static string? TryResolveHostMirrorPath(string? hostWorkspaceRoot, BrainId brain, string relative)
    {
        if (string.IsNullOrWhiteSpace(hostWorkspaceRoot))
        {
            return null;
        }

        var brainRoot = Path.GetFullPath(Path.Combine(hostWorkspaceRoot.Trim(), "brains", brain.Value, "workspace"));
        var target = string.IsNullOrEmpty(relative)
            ? brainRoot
            : Path.GetFullPath(Path.Combine(brainRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

        var prefix = brainRoot.EndsWith(Path.DirectorySeparatorChar) ? brainRoot : brainRoot + Path.DirectorySeparatorChar;
        if (!string.Equals(target, brainRoot, StringComparison.OrdinalIgnoreCase)
            && !target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Workspace path '{relative}' escapes the brain workspace root.");
        }

        return target;
    }

    public static string? ResolveStudioWebDir(string studioId)
    {
        if (string.IsNullOrWhiteSpace(studioId))
        {
            return null;
        }

        var normalized = studioId.Trim().ToLowerInvariant();
        if (normalized.IndexOfAny(['/', '\\', '.']) >= 0)
        {
            return null;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var artcraftWeb = Path.Combine(localAppData, "IntoChat.OS", "artcraft-web");
            if (Directory.Exists(artcraftWeb))
            {
                var best = Directory.EnumerateDirectories(artcraftWeb, $"{normalized}-*")
                    .Where(static d => File.Exists(Path.Combine(d, "index.html")))
                    .OrderByDescending(static d => Path.GetFileName(d), VersionedDirectoryNameComparer.Instance)
                    .FirstOrDefault();
                if (best is not null)
                {
                    return Path.GetFullPath(best);
                }
            }
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            if (OperatingSystem.IsMacOS())
            {
                var macAppSupport = Path.Combine(userProfile, "Library", "Application Support", "IntoChat.OS", "artcraft-web");
                if (Directory.Exists(macAppSupport))
                {
                    var best = Directory.EnumerateDirectories(macAppSupport, $"{normalized}-*")
                        .Where(static d => File.Exists(Path.Combine(d, "index.html")))
                        .OrderByDescending(static d => Path.GetFileName(d), VersionedDirectoryNameComparer.Instance)
                        .FirstOrDefault();
                    if (best is not null)
                    {
                        return Path.GetFullPath(best);
                    }
                }
            }

            var studioRoot = Path.Combine(userProfile, ".intochat", "software", "artcraft", normalized);
            if (Directory.Exists(studioRoot))
            {
                var best = Directory.EnumerateDirectories(studioRoot)
                    .Where(static ver => File.Exists(Path.Combine(ver, "web", "index.html")))
                    .OrderByDescending(static ver => Path.GetFileName(ver), VersionedDirectoryNameComparer.Instance)
                    .Select(static ver => Path.Combine(ver, "web"))
                    .FirstOrDefault();
                if (best is not null)
                {
                    return Path.GetFullPath(best);
                }
            }
        }

        return null;
    }

    public static string? GetInstalledVersion(string studioId)
    {
        var webDir = ResolveStudioWebDir(studioId);
        if (string.IsNullOrWhiteSpace(webDir))
        {
            return null;
        }

        var normalized = studioId.Trim().ToLowerInvariant();
        var dirName = Path.GetFileName(webDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.Equals(dirName, "web", StringComparison.OrdinalIgnoreCase))
        {
            var versionDir = Path.GetDirectoryName(webDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var ver = Path.GetFileName(versionDir);
            return string.IsNullOrWhiteSpace(ver) ? null : ver.TrimStart('v', 'V');
        }

        var prefix = normalized + "-";
        if (dirName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && dirName.Length > prefix.Length)
        {
            return dirName[prefix.Length..].TrimStart('v', 'V');
        }

        return string.IsNullOrWhiteSpace(dirName) ? null : dirName;
    }

    public static int CompareVersionedDirectoryNames(string? left, string? right)
        => VersionedDirectoryNameComparer.Instance.Compare(left, right);

    private sealed class VersionedDirectoryNameComparer : IComparer<string?>
    {
        public static readonly VersionedDirectoryNameComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            var vx = TryParseTrailingVersion(x);
            var vy = TryParseTrailingVersion(y);
            if (vx is not null && vy is not null)
            {
                var cmp = vx.CompareTo(vy);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            return StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }

        private static Version? TryParseTrailingVersion(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var trimmed = name.Trim();
            var dash = trimmed.LastIndexOf('-');
            var candidate = dash >= 0 && dash + 1 < trimmed.Length ? trimmed[(dash + 1)..] : trimmed;
            if (candidate.StartsWith('v') || candidate.StartsWith('V'))
            {
                candidate = candidate[1..];
            }

            return Version.TryParse(candidate, out var version) ? version : null;
        }
    }
}
