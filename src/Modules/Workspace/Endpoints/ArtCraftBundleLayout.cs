using System.IO.Compression;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

// How a studio's release bundle is laid out on disk and served. One rule resolves every asset: a path as the browser asked for it,
// or, for a wasm-bindgen snippet a nested module imports relative to itself (PhotoCraft's app/photocraft-web.js imports
// ./snippets/..., which the release ships at the bundle root), the same snippets path from the root. The verifier checks every
// static relative import of a bundle with that rule, so a release whose modules would not load is caught at install and in tests.
internal static partial class ArtCraftBundleLayout
{
    private const string Snippets = "snippets/";

    // Files the release ships compressed already (PhotoCraft's gzipped wasm parts) or that the page rewrites per request.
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

    // A client-side route of the studio page: no file extension, no traversal. Anything else that is not on disk is a 404.
    public static bool IsDeepLink(string assetPath)
        => !assetPath.Contains("..", StringComparison.Ordinal) && !assetPath.Contains('\\') &&!assetPath.Contains('%')
            && !Path.GetFileName(assetPath.TrimEnd('/')).Contains('.');

    // A file whose name or folder carries a content hash never changes: it is cached for a year. Everything else (index.html,
    // PhotoCraft's app/photocraft-web.js and app/parts.txt, which keep their names between releases) revalidates every time.
    public static string CacheControl(string assetPath)
        => HashedPattern().IsMatch(assetPath) ? "public, max-age=31536000, immutable" : "no-cache";

    // Every static relative import of the bundle's pages and modules that does not resolve, as "file -> import".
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
                var resolved = Normalize(folder + target[2..]);
                if (resolved is null || Resolve(root, resolved) is null) { missing.Add($"{fromRoot} -> {target}"); }
            }
        }
        return missing;
    }

    // Writes .br and .gz next to each compressible asset, once, so the endpoint serves them without compressing per request.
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

    // The pre-compressed sidecar of file the request accepts, best first: (path, Content-Encoding), or null.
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
        var candidate = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    private static string? Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part is "" or ".") { continue; }
            if (part == "..")
            {
                if (parts.Count == 0) { return null; }
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    // import x from './a.js'; import './a.js'; export * from './a.js'; import('./a.js'); <script src="./a.js">;
    // <link rel="modulepreload" href="./a.js">; init({ module_or_path: './a.wasm' }).
    [GeneratedRegex("""(?:\bfrom\s*|\bimport\s*\(?\s*|\bmodule_or_path\s*:\s*|\b(?:src|href)\s*=\s*)["'](?<path>\./[^"'?#\s]+\.(?:m?js|wasm))["']""")]
    private static partial Regex ImportPattern();

    [GeneratedRegex(@"[-_.][0-9a-f]{16}(?:[-_./]|$)")]
    private static partial Regex HashedPattern();

    [GeneratedRegex(@"\.part-[a-z]+$")]
    private static partial Regex PartPattern();
}
