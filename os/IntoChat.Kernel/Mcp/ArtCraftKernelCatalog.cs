using ArtCraft.Software.Suite.Contracts;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Kernel.Mcp;

internal static class ArtCraftKernelCatalog
{
    public const string DefaultMountRoot = "/workspaces";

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

    public static bool IsArtCraftStudio(string? studioId) => Find(studioId) is not null;

    public static ArtCraftStudioDescriptor? Find(string? studioId)
    {
        if (string.IsNullOrWhiteSpace(studioId)) { return null; }
        var normalized = studioId.Trim().ToLowerInvariant() switch
        {
            "videocraft" => "filmcraft",
            var id => id,
        };
        return All.FirstOrDefault(s => string.Equals(s.Id, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static ArtCraftStudioDescriptor? FindByExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) { return null; }
        var ext = Path.GetExtension(path.Trim());
        return string.IsNullOrEmpty(ext)
            ? null
            : All.FirstOrDefault(s => s.SupportedExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)));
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
        if (string.IsNullOrWhiteSpace(studioId)) { return null; }
        var normalized = studioId.Trim().ToLowerInvariant();
        if (normalized.IndexOfAny(['/', '\\', '.']) >= 0) { return null; }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var artcraftWeb = Path.Combine(localAppData, "IntoChat.OS", "artcraft-web");
            if (Directory.Exists(artcraftWeb))
            {
                var best = Directory.EnumerateDirectories(artcraftWeb, $"{normalized}-*")
                    .Where(static d => File.Exists(Path.Combine(d, "index.html")))
                    .OrderByDescending(static d => d, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (best is not null) { return Path.GetFullPath(best); }
            }
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            var studioRoot = Path.Combine(userProfile, ".intochat", "software", "artcraft", normalized);
            if (Directory.Exists(studioRoot))
            {
                var best = Directory.EnumerateDirectories(studioRoot)
                    .Select(static ver => Path.Combine(ver, "web"))
                    .Where(static web => File.Exists(Path.Combine(web, "index.html")))
                    .OrderByDescending(static web => web, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (best is not null) { return Path.GetFullPath(best); }
            }
        }

        return null;
    }
}
