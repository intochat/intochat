using System.IO.Compression;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.Apps;

public static partial class ArtCraftBundleLayout
{
    private const string Snippets = "snippets/";

    private static readonly string[] Precompressible = [".wasm", ".js", ".mjs", ".css", ".svg", ".json", ".txt"];

    public static string? Resolve(string bundleRoot, string assetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleRoot);
        var root = Path.GetFullPath(bundleRoot);
        var relative = assetPath.Replace('\\', '/').TrimStart('/');
        if (relative.Length == 0) { return null; }
        if (Inside(root, relative) is { } direct && File.Exists(direct)) { return direct; }
        var nested = relative.IndexOf("/" + Snippets, StringComparison.Ordinal);
        return nested > 0 && Inside(root, relative[(nested + 1)..]) is { } snippet && File.Exists(snippet) ? snippet : null;
    }

    public static bool IsDeepLink(string assetPath)
        => !assetPath.Contains("..", StringComparison.Ordinal) && !assetPath.Contains('\\') && !assetPath.Contains('%')
            && !Path.GetFileName(assetPath.TrimEnd('/')).Contains('.');

    public static string CacheControl(string assetPath)
        => HashedPattern().IsMatch(assetPath) ? "public, max-age=31536000, immutable" : "no-cache";

    public static IReadOnlyList<string> UnresolvedImports(string bundleRoot)
    {
        var root = Path.GetFullPath(bundleRoot);
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(static f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)))
        {
            var fromRoot = Path.GetRelativePath(root, file).Replace('\\', '/');
            var folder = fromRoot.Contains('/') ? fromRoot[..(fromRoot.LastIndexOf('/') + 1)] : "";
            foreach (Match match in ImportPattern().Matches(File.ReadAllText(file)))
            {
                var target = match.Groups["path"].Value;
                if (!IntoChat.OS.Host.Primitives.SafeRelativePath.TryParse(folder + target[2..], out var resolved) || Resolve(root, resolved.Value) is null)
                { missing.Add($"{fromRoot} -> {target}"); }
            }
        }
        return missing;
    }

    public static void WritePrecompressed(string bundleRoot)
    {
        foreach (var file in Directory.EnumerateFiles(bundleRoot, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (!Precompressible.Contains(extension, StringComparer.OrdinalIgnoreCase)) { continue; }
            Write(file, file + ".br", static output => new BrotliStream(output, CompressionLevel.Optimal));
            Write(file, file + ".gz", static output => new GZipStream(output, CompressionLevel.Optimal));
        }
    }

    public static (string Path, string Encoding)? Sidecar(string file, string? acceptEncoding)
    {
        if (string.IsNullOrWhiteSpace(acceptEncoding) || PartPattern().IsMatch(Path.GetFileName(file))) { return null; }
        foreach (var (suffix, encoding) in new[] { (".br", "br"), (".gz", "gzip") })
        {
            if (Accepts(acceptEncoding, encoding) && File.Exists(file + suffix)) { return (file + suffix, encoding); }
        }
        return null;
    }

    private static bool Accepts(string header, string encoding)
        => header.Split(',').Select(static part => part.Split(';')).Any(part =>
            string.Equals(part[0].Trim(), encoding, StringComparison.OrdinalIgnoreCase)
            && !part.Skip(1).Any(static q => q.Trim().Replace(" ", "", StringComparison.Ordinal) is "q=0" or "q=0.0" or "q=0.00" or "q=0.000"));

    private static void Write(string source, string target, Func<Stream, Stream> encoder)
    {
        if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(source)) { return; }
        var staging = target + ".tmp";
        using (var input = File.OpenRead(source))
        using (var output = File.Create(staging))
        using (var encoded = encoder(output))
        { input.CopyTo(encoded); }
        File.Move(staging, target, overwrite: true);
    }

    private static string? Inside(string root, string relative)
    {
        try
        {
            return PathConfinement.ResolveUnder(root, relative, refuseLinks: true);
        }
        catch (ConfinementDenied)
        {
            return null;
        }
    }

    [GeneratedRegex("""(?:\bfrom\s*|\bimport\s*\(?\s*|\bmodule_or_path\s*:\s*|\b(?:src|href)\s*=\s*)["'](?<path>\./[^"'?#\s]+\.(?:m?js|wasm))["']""")]
    private static partial Regex ImportPattern();

    [GeneratedRegex(@"[-_.][0-9a-f]{16}(?:[-_./]|$)")]
    private static partial Regex HashedPattern();

    [GeneratedRegex(@"\.part-[a-z]+$")]
    private static partial Regex PartPattern();
}
