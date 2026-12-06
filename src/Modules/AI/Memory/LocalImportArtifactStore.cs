namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Stages uploaded SQLite export streams per brain under a local/mounted workspace directory
/// and resolves either staged artifact IDs (<c>artifact://...</c>) or local file/directory paths.
/// In cloud deployments, swap this registration with a Blob Storage backed <see cref="IImportArtifactStore"/>.
/// </summary>
public sealed class LocalImportArtifactStore : IImportArtifactStore
{
    private const string ArtifactPrefix = "artifact://";
    private readonly string _rootDirectory;

    public LocalImportArtifactStore(string? rootDirectory = null)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Path.GetTempPath(), "intochat-memory-imports")
            : rootDirectory;
    }

    public async Task<string> SaveAsync(string brainId, string fileName, Stream content, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);

        var safeBrain = SanitizeSegment(brainId);
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext)) { ext = ".sqlite"; }
        var id = $"{Guid.NewGuid():N}{ext}";

        var dir = Path.Combine(_rootDirectory, safeBrain);
        Directory.CreateDirectory(dir);
        var targetPath = Path.Combine(dir, id);

        await using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(fs, ct).ConfigureAwait(false);

        return $"{ArtifactPrefix}{safeBrain}/{id}";
    }

    public Task<string?> ResolvePathAsync(string brainId, string artifactIdOrPath, ExportKind kind, CancellationToken ct = default)
    {
        _ = ct;
        if (string.IsNullOrWhiteSpace(artifactIdOrPath))
        {
            return Task.FromResult<string?>(null);
        }

        var trimmed = artifactIdOrPath.Trim();

        if (trimmed.StartsWith(ArtifactPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var relative = trimmed[ArtifactPrefix.Length..].Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(_rootDirectory, relative));
            var rootFull = Path.GetFullPath(_rootDirectory);
            if (!fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                return Task.FromResult<string?>(null);
            }

            return Task.FromResult<string?>(fullPath);
        }

        // Preserve sqlite: neuron references untouched
        if (trimmed.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<string?>(trimmed);
        }

        if (File.Exists(trimmed))
        {
            return Task.FromResult<string?>(trimmed);
        }

        // Auto-resolve directory paths (e.g. E:\intochat\exports\calendar -> calendar.sqlite)
        if (Directory.Exists(trimmed))
        {
            var expected = kind == ExportKind.CalendarSqlite ? "calendar.sqlite" : "plaud.sqlite";
            var candidate = Path.Combine(trimmed, expected);
            if (File.Exists(candidate))
            {
                return Task.FromResult<string?>(candidate);
            }

            var firstSqlite = Directory.EnumerateFiles(trimmed, "*.sqlite").FirstOrDefault();
            return Task.FromResult(firstSqlite);
        }

        return Task.FromResult<string?>(trimmed);
    }

    private static string SanitizeSegment(string value)
        => string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
}
