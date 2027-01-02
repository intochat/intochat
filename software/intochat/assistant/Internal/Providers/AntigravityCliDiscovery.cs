using System.Diagnostics;
using IntoChat.Sdk.AI;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed record AntigravityDiscoverySnapshot(
    bool IsInstalled,
    bool IsSignedIn,
    string StatusDetail,
    ModelDescriptorDto[] Models,
    DateTimeOffset CapturedUtc);

internal sealed class AntigravityCliDiscovery(TimeProvider clock, string? searchPath = null)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private AntigravityDiscoverySnapshot? _cached;

    public async Task<AntigravityDiscoverySnapshot> DiscoverAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        if (!forceRefresh && _cached is { } hit && now - hit.CapturedUtc < CacheTtl)
        {
            return hit;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = clock.GetUtcNow();
            if (!forceRefresh && _cached is { } hit2 && now - hit2.CapturedUtc < CacheTtl)
            {
                return hit2;
            }

            var agyExe = ResolveExecutable();
            if (agyExe is null)
            {
                return _cached = new AntigravityDiscoverySnapshot(
                    IsInstalled: false,
                    IsSignedIn: false,
                    StatusDetail: "Install the agy CLI",
                    Models: [],
                    CapturedUtc: now);
            }

            var (usageOk, usageOut) = await RunCliAsync(agyExe, "usage", ct).ConfigureAwait(false);
            if (!usageOk)
            {
                return _cached = new AntigravityDiscoverySnapshot(
                    IsInstalled: true,
                    IsSignedIn: false,
                    StatusDetail: "Sign in via agy login",
                    Models: [],
                    CapturedUtc: now);
            }

            var (modelsOk, modelsOut) = await RunCliAsync(agyExe, "models", ct).ConfigureAwait(false);
            var parsed = modelsOk ? ParseModelsOutput(modelsOut) : [];
            var summary = string.IsNullOrWhiteSpace(usageOut)
                ? $"Signed in · Antigravity CLI ({parsed.Length} models)"
                : $"Signed in · Antigravity CLI";

            return _cached = new AntigravityDiscoverySnapshot(
                IsInstalled: true,
                IsSignedIn: true,
                StatusDetail: summary,
                Models: parsed,
                CapturedUtc: clock.GetUtcNow());
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static ModelDescriptorDto[] ParseModelsOutput(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return [];
        }

        var list = new List<ModelDescriptorDto>();
        foreach (var rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("MODEL", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var id = parts.Length > 0 ? parts[0] : line;
            var display = parts.Length > 1 ? parts[1] : id;
            list.Add(new ModelDescriptorDto(
                ModelId: $"antigravity/{id}",
                DisplayName: display,
                Subtitle: "Text only, no attachments",
                IsLocal: false)
            {
                Tags = ["Antigravity CLI"],
            });
        }

        // Order Gemini models first per product default.
        return
        [
            .. list
                .OrderByDescending(static m => m.DisplayName.Contains("Gemini", StringComparison.OrdinalIgnoreCase)
                    || m.ModelId.Contains("gemini", StringComparison.OrdinalIgnoreCase))
                .ThenBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase),
        ];
    }

    internal string? ResolveExecutable()
    {
        var pathEnv = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        string[] candidates = OperatingSystem.IsWindows()
            ? ["agy.exe", "agy.cmd", "agy.bat"]
            : ["agy"];

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var name in candidates)
            {
                var full = Path.GetFullPath(Path.Combine(dir, name));
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }

        return null;
    }

    private static async Task<(bool Ok, string Stdout)> RunCliAsync(string exe, string arguments, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ProbeTimeout);
        using var folder = new EmptyWorkingFolder();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                WorkingDirectory = folder.Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };

        try
        {
            if (!process.Start())
            {
                return (false, string.Empty);
            }

            var output = await process.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return (process.ExitCode == 0, output);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            try { if (!process.HasExited) { process.Kill(entireProcessTree: true); } }
            catch (Exception killEx) when (killEx is not OutOfMemoryException) { _ = killEx; }
            return (false, string.Empty);
        }
    }
}
