using System.Collections.Frozen;

namespace IntoChat.Sdk.Storage;

public enum StorageSourceKind
{
    LocalPc = 0,
    Workspace = 1,
    GoogleDrive = 2,
    Cloud = 3,
    Mesh = 4,
}

public sealed record FileAssociation(
    string Extension,
    string AppId,
    string AppDisplayName,
    string IconAsset,
    string Category);

public static class FileAssociationCatalog
{
    private static readonly FileAssociation Fallback = new(
        Extension: "",
        AppId: "files",
        AppDisplayName: "Files",
        IconAsset: "assets/icons/apps/files.png",
        Category: "Files");

    private static readonly FrozenDictionary<string, FileAssociation> Map = CreateMap();

    public static FileAssociation Resolve(string? pathOrFileName)
    {
        if (string.IsNullOrWhiteSpace(pathOrFileName))
        {
            return Fallback;
        }

        var ext = Path.GetExtension(pathOrFileName.Trim());
        if (string.IsNullOrEmpty(ext))
        {
            return Fallback;
        }

        return Map.TryGetValue(ext, out var found) ? found : Fallback;
    }

    private static FrozenDictionary<string, FileAssociation> CreateMap()
    {
        var entries = new Dictionary<string, FileAssociation>(StringComparer.OrdinalIgnoreCase);

        void Register(string appId, string displayName, string iconAsset, string category, params string[] extensions)
        {
            foreach (var ext in extensions)
            {
                entries[ext] = new FileAssociation(ext, appId, displayName, iconAsset, category);
            }
        }

        Register("gridcraft", "GridCraft", "assets/brands/artcraft/gridcraft.png", "Spreadsheets", ".xlsx", ".xls", ".csv", ".tsv", ".gridcraft");
        Register("figcraft", "FigCraft", "assets/brands/artcraft/figcraft.png", "Designs", ".figcraft");
        Register("pdfcraft", "PdfCraft", "assets/brands/artcraft/pdfcraft.png", "PDFs", ".pdf");
        Register("wordcraft", "WordCraft", "assets/brands/artcraft/wordcraft.png", "Documents", ".wordcraft", ".docx", ".doc");
        Register("deckcraft", "DeckCraft", "assets/brands/artcraft/deckcraft.png", "Presentations", ".deckcraft", ".pptx");
        Register("vectorcraft", "VectorCraft", "assets/brands/artcraft/vectorcraft.png", "Designs", ".vectorcraft", ".svg");
        Register("photocraft", "PhotoCraft", "assets/brands/artcraft/photocraft.png", "Images", ".photocraft", ".png", ".jpg", ".jpeg", ".webp");
        Register("filmcraft", "FilmCraft", "assets/brands/artcraft/filmcraft.png", "Video", ".filmcraft", ".mp4", ".webm");
        Register("soundcraft", "SoundCraft", "assets/brands/artcraft/soundcraft.png", "Audio", ".soundcraft", ".wav", ".mp3", ".flac");
        Register("cadcraft", "CADCraft", "assets/brands/artcraft/cadcraft.png", "3D & CAD", ".cadcraft", ".step", ".stl");
        Register("effectcraft", "EffectCraft", "assets/brands/artcraft/effectcraft.png", "Motion", ".effectcraft", ".ecproj", ".lottie");
        Register("notes", "Notes", "assets/icons/apps/notes.png", "Notes", ".md", ".txt");
        Register("markdraw", "Markdraw", "assets/icons/apps/markdraw.png", "Diagrams", ".markdraw");
        Register("data-studio", "Data Studio", "assets/icons/apps/data_studio.png", "Databases", ".sql", ".sqlite", ".db");

        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
