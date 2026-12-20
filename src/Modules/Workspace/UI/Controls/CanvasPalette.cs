using System.Text.Json;

namespace IntoChat.OS.Modules.UI.Controls;

internal sealed record CanvasPalette(
    Dictionary<string, string> DefaultColors,
    Dictionary<string, string> NamedColors,
    Dictionary<string, (double Width, double Height)> DefaultSizes)
{
    public static CanvasPalette Load()
    {
        var assembly = typeof(CanvasPalette).Assembly;
        var resourceName = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("CanvasSchema.json", StringComparison.Ordinal));
        if (resourceName is null) { return CreateFallback(); }
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null) { return CreateFallback(); }
        using var doc = JsonDocument.Parse(stream);
        return FromJson(doc.RootElement);
    }

    public static CanvasPalette CreateFallback() => new(
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Diamond"] = "#f59e0b",
            ["Ellipse"] = "#10b981",
            ["Frame"] = "#64748b",
            ["Default"] = "#38bdf8",
        },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["blue"] = "#60a5fa",
            ["green"] = "#10b981",
            ["emerald"] = "#10b981",
            ["teal"] = "#34d399",
            ["cyan"] = "#34d399",
            ["purple"] = "#c084fc",
            ["violet"] = "#c084fc",
            ["indigo"] = "#818cf8",
            ["amber"] = "#f59e0b",
            ["yellow"] = "#f59e0b",
            ["orange"] = "#f59e0b",
            ["red"] = "#f87171",
            ["rose"] = "#f87171",
            ["gray"] = "#64748b",
            ["grey"] = "#64748b",
            ["slate"] = "#64748b",
            ["white"] = "#e2e8f0",
            ["black"] = "#475569",
        },
        new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Frame"] = (840, 420),
            ["Freedraw"] = (140, 64),
            ["Text"] = (180, 36),
            ["Default"] = (200, 76),
        });

    public static CanvasPalette FromJson(JsonElement root)
    {
        var fallback = CreateFallback();
        ReadMap(root, "defaultColors", fallback.DefaultColors);
        ReadMap(root, "namedColors", fallback.NamedColors);
        if (root.TryGetProperty("defaultSizes", out var sizesEl) && sizesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in sizesEl.EnumerateObject())
            {
                if (prop.Value.TryGetProperty("width", out var w) && prop.Value.TryGetProperty("height", out var h))
                {
                    fallback.DefaultSizes[prop.Name] = (w.GetDouble(), h.GetDouble());
                }
            }
        }
        return fallback;
    }

    private static void ReadMap(JsonElement root, string name, Dictionary<string, string> target)
    {
        if (!root.TryGetProperty(name, out var map) || map.ValueKind != JsonValueKind.Object) { return; }
        foreach (var prop in map.EnumerateObject())
        {
            if (prop.Value.GetString() is { } val) { target[prop.Name] = val; }
        }
    }
}
