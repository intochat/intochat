using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using IntoChat.Modules.Devices;

namespace IntoChat.Host.Execution;

public sealed class CachedToolEnvironmentProbe(
    IConsentedFolderRootProvider? rootSource = null,
    TimeProvider? timeProvider = null) : IToolEnvironmentProbe
{
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);

    private static readonly string[] KnownCliTools =
    [
        "dotnet",
        "git",
        "rg",
        "python",
        "node",
        "dumpbin",
        "ilspycmd",
        "Airesoft.DisAsm",
        "windbg",
        "radare2",
        "gh",
        "claude",
        "codex",
    ];

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    public async Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = NormalizeKey(brainId);
        var now = _timeProvider.GetUtcNow();
        if (_cache.TryGetValue(key, out var cached) && now - cached.ProbedAt < DefaultTtl)
        {
            return cached.Snapshot;
        }

        var snapshot = await BuildSnapshotAsync(key, now, cancellationToken).ConfigureAwait(false);
        _cache[key] = new CacheEntry(snapshot, now);
        return snapshot;
    }

    public void InvalidateCache(string? brainId = null)
    {
        if (string.IsNullOrWhiteSpace(brainId))
        {
            _cache.Clear();
            return;
        }

        _ = _cache.TryRemove(NormalizeKey(brainId), out _);
    }

    private async Task<ToolEnvironmentSnapshot> BuildSnapshotAsync(
        string brainId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var roots = rootSource is not null && brainId.Length > 0
            ? await rootSource.GetConsentedRootsAsync(brainId, cancellationToken).ConfigureAwait(false)
            : [];
        var tools = ProbeDetectedCliTools();
        return new ToolEnvironmentSnapshot(
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            DetectPreferredShell(),
            roots,
            tools,
            now);
    }

    private static DetectedCliTool[] ProbeDetectedCliTools()
    {
        var found = new List<DetectedCliTool>(KnownCliTools.Length);
        foreach (var name in KnownCliTools)
        {
            if (ExecutableLocator.TryResolve(name, out var path))
            {
                found.Add(new DetectedCliTool(name, path));
            }
        }

        return [.. found];
    }

    private static string DetectPreferredShell()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? ["pwsh", "powershell", "cmd"]
            : ["bash", "zsh", "sh"];
        foreach (var shell in candidates)
        {
            if (ExecutableLocator.TryResolve(shell, out _))
            {
                return shell;
            }
        }

        return OperatingSystem.IsWindows() ? "cmd" : "sh";
    }

    private static string NormalizeKey(string? brainId) => string.IsNullOrWhiteSpace(brainId) ? string.Empty : brainId.Trim();

    private sealed record CacheEntry(ToolEnvironmentSnapshot Snapshot, DateTimeOffset ProbedAt);
}
