using System.Text;

namespace IntoChat.Markdraw;

internal static class MarkdrawScenes
{
    private static readonly Lazy<string> ArchitectureCached = new(static () => ReadScene("default-architecture.markdraw"));
    private static readonly Lazy<string> PipelineCached = new(static () => ReadScene("default-pipeline.markdraw"));

    public static string Architecture => ArchitectureCached.Value;
    public static string Pipeline => PipelineCached.Value;

    private static string ReadScene(string fileName)
    {
        var assembly = typeof(MarkdrawScenes).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Embedded Markdraw scene '{fileName}' was not found.");

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded Markdraw scene '{resourceName}' could not be opened.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
    }
}
