using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class LocalPcResourceExecutor
{
    private async Task<PcResourceResponse> ExecuteFolderAsync(PcResourceRequest request, CancellationToken ct)
    {
        if (!consent.AllowWindowsFolderGateway) { return Deny("consent-disabled: IWindowsFolderGateway is disabled on this PC."); }
        if (rootProvider is null) { return Deny("No consented folder root provider is configured on this PC."); }
        if (!TryParseFolderPayload(request, out var payload)) { return Deny("Invalid folder payload JSON."); }

        var roots = await rootProvider.GetConsentedRootsAsync(IntoChatOSNames.DefaultOwnerBrainId, ct).ConfigureAwait(false);
        var rootMap = BuildRootMap(roots, _logger);
        if (rootMap.Count == 0) { return Deny("No user-consented folders are available on this PC."); }

        var rootLabel = payload.RootLabel?.Trim();
        if (string.IsNullOrWhiteSpace(rootLabel) || !rootMap.TryGetValue(rootLabel, out var hostRoot))
        {
            return Deny($"Folder root '{payload.RootLabel ?? ""}' is not a consented root on this PC.");
        }

        return await DispatchFolderOperationAsync(request.Operation, rootLabel, hostRoot, payload, ct).ConfigureAwait(false);
    }

    private bool TryParseFolderPayload(PcResourceRequest request, out FolderResourcePayload payload)
    {
        try
        {
            payload = string.IsNullOrWhiteSpace(request.PayloadJson)
                ? new FolderResourcePayload()
                : JsonSerializer.Deserialize(request.PayloadJson, DeviceWireJson.Default.FolderResourcePayload) ?? new FolderResourcePayload();
            return true;
        }
        catch (JsonException error)
        {
            logger?.LogWarning(error, "Malformed Mode B folder payload JSON for job {JobId}.", request.JobId);
            payload = new FolderResourcePayload();
            return false;
        }
    }

    private async Task<PcResourceResponse> DispatchFolderOperationAsync(
        string? rawOperation,
        string rootLabel,
        string hostRoot,
        FolderResourcePayload payload,
        CancellationToken ct)
    {
        var operation = (rawOperation ?? string.Empty).Trim().ToLowerInvariant();
        try
        {
            var normalizedRoot = PathConfinement.Normalize(hostRoot);
            if (!Directory.Exists(normalizedRoot)) { return Deny($"Consented root '{rootLabel}' does not exist on this PC."); }

            var allowRoot = operation is "list" or "search" or "exists" or "stat";
            var fullPath = ResolveConfinedTarget(normalizedRoot, payload.RelativePath, allowRoot);
            return operation switch
            {
                "list" => ListEntries(normalizedRoot, fullPath),
                "read-text" => await ReadTextAsync(fullPath, ct).ConfigureAwait(false),
                "write-text" => await WriteTextAsync(fullPath, payload.Content ?? string.Empty, ct).ConfigureAwait(false),
                "exists" => OkFolder(new FolderResourceResult(Exists: File.Exists(fullPath) || Directory.Exists(fullPath))),
                "stat" => StatEntry(normalizedRoot, fullPath),
                "search" => SearchEntries(normalizedRoot, fullPath, payload.SearchPattern),
                _ => Deny($"Unsupported folder operation '{rawOperation}'."),
            };
        }
        catch (Exception error) when (error is ConfinementDenied or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return Deny(error.Message);
        }
    }

    private PcResourceResponse ListEntries(string normalizedRoot, string targetDir)
    {
        if (!Directory.Exists(targetDir)) { return Deny("Directory was not found inside the consented root."); }

        var entries = new List<ConnectedResourceEntry>();
        foreach (var entry in new DirectoryInfo(targetDir).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { continue; }
            entries.Add(ToEntry(normalizedRoot, entry));
        }

        entries.Sort(static (a, b) =>
        {
            var cmp = b.IsDirectory.CompareTo(a.IsDirectory);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });
        return OkFolder(new FolderResourceResult(Entries: [.. entries]));
    }

    private async Task<PcResourceResponse> ReadTextAsync(string fullPath, CancellationToken ct)
    {
        if (!File.Exists(fullPath)) { return Deny("File was not found inside the consented root."); }
        var info = new FileInfo(fullPath);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { return Deny("Symlinks and junctions are not permitted."); }
        if (info.Length > MaxReadBytes) { return Deny($"File exceeds maximum readable size ({MaxReadBytes / (1024 * 1024)} MiB)."); }

        var text = await File.ReadAllTextAsync(fullPath, ct).ConfigureAwait(false);
        return OkFolder(new FolderResourceResult(TextContent: text));
    }

    private async Task<PcResourceResponse> WriteTextAsync(string fullPath, string content, CancellationToken ct)
    {
        if ((File.Exists(fullPath) || Directory.Exists(fullPath)) && File.GetAttributes(fullPath).HasFlag(FileAttributes.ReparsePoint))
        {
            return Deny("Symlinks and junctions are not permitted.");
        }

        var parent = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(parent))
        {
            var probe = parent;
            while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe)) { probe = Path.GetDirectoryName(probe); }
            if (!string.IsNullOrEmpty(probe)) { PathConfinement.RequireNoLinks(probe); }
            Directory.CreateDirectory(parent);
            PathConfinement.RequireNoLinks(parent);
        }

        await File.WriteAllTextAsync(fullPath, content, ct).ConfigureAwait(false);
        return OkFolder(new FolderResourceResult());
    }

    private PcResourceResponse StatEntry(string normalizedRoot, string fullPath)
    {
        if (File.Exists(fullPath))
        {
            var info = new FileInfo(fullPath);
            return info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                ? Deny("Symlinks and junctions are not permitted.")
                : OkFolder(new FolderResourceResult(Exists: true, Entries: [ToEntry(normalizedRoot, info)]));
        }

        if (Directory.Exists(fullPath))
        {
            var info = new DirectoryInfo(fullPath);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { return Deny("Symlinks and junctions are not permitted."); }
            var rel = string.Equals(PathConfinement.Normalize(info.FullName), normalizedRoot, StringComparison.OrdinalIgnoreCase)
                ? ""
                : Path.GetRelativePath(normalizedRoot, info.FullName).Replace('\\', '/');
            var entry = new ConnectedResourceEntry(info.Name, rel, true, 0L, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
            return OkFolder(new FolderResourceResult(Exists: true, Entries: [entry]));
        }

        return OkFolder(new FolderResourceResult(Exists: false, Entries: []));
    }

    private PcResourceResponse SearchEntries(string normalizedRoot, string startDir, string? pattern)
    {
        if (!Directory.Exists(startDir)) { return Deny("Search directory was not found inside the consented root."); }

        var needle = string.IsNullOrWhiteSpace(pattern) ? "*" : pattern.Trim();
        var matches = new List<ConnectedResourceEntry>();
        var queue = new Queue<DirectoryInfo>();
        queue.Enqueue(new DirectoryInfo(startDir));

        while (queue.Count > 0 && matches.Count < 200)
        {
            var current = queue.Dequeue();
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) { continue; }
            ScanDirectoryForSearch(normalizedRoot, current, needle, queue, matches);
        }

        return OkFolder(new FolderResourceResult(Entries: [.. matches]));
    }

    private static void ScanDirectoryForSearch(
        string normalizedRoot,
        DirectoryInfo current,
        string needle,
        Queue<DirectoryInfo> queue,
        List<ConnectedResourceEntry> matches)
    {
        foreach (var entry in current.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { continue; }
            if (entry is DirectoryInfo subDir) { queue.Enqueue(subDir); }
            if (needle == "*" || entry.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(ToEntry(normalizedRoot, entry));
                if (matches.Count >= 200) { break; }
            }
        }
    }

    private static ConnectedResourceEntry ToEntry(string normalizedRoot, FileSystemInfo entry)
    {
        var isDir = entry is DirectoryInfo;
        var size = isDir ? 0L : ((FileInfo)entry).Length;
        var rel = Path.GetRelativePath(normalizedRoot, entry.FullName).Replace('\\', '/');
        return new ConnectedResourceEntry(entry.Name, rel, isDir, size, new DateTimeOffset(entry.LastWriteTimeUtc, TimeSpan.Zero));
    }

    private static string ResolveConfinedTarget(string normalizedRoot, string? relativePath, bool allowRoot)
    {
        var trimmed = (relativePath ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, ".", StringComparison.Ordinal))
        {
            if (!allowRoot) { throw new UnauthorizedAccessException("A non-root relative path is required."); }
            return PathConfinement.Resolve([normalizedRoot], normalizedRoot);
        }

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal)
            || Path.IsPathRooted(trimmed) || Path.IsPathFullyQualified(trimmed) || trimmed.Contains(':', StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Path '{trimmed}' must be relative to the consented folder root.");
        }

        foreach (var segment in trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(segment, "..", StringComparison.Ordinal) || string.Equals(segment, ".", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Path traversal segment in '{trimmed}' is not permitted.");
            }
        }

        var osRelative = trimmed.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var resolved = PathConfinement.Resolve([normalizedRoot], osRelative);
        PathConfinement.RequireNoLinks(resolved);
        return resolved;
    }
}
