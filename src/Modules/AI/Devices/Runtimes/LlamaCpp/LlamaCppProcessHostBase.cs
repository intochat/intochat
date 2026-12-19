using System.IO.Compression;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal abstract class LlamaCppProcessHost : IDisposable, IAsyncDisposable
{
    public abstract Uri? ActiveEndpoint { get; }

    public abstract ModelId? ActiveModel { get; }

    public abstract Task<Uri> EnsureRunningAsync(
        LlamaCppModelSpec spec,
        string weightsPath,
        string? mmprojPath,
        string serverExecutablePath,
        int contextWindowTokens,
        Hardware hardware,
        CancellationToken ct);

    public abstract Task StopIfModelAsync(ModelId id, CancellationToken ct);

    public abstract void Dispose();

    public virtual ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    internal static async Task ExtractArchiveAsync(string archivePath, string destinationDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destinationDir);
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, destinationDir, overwriteFiles: true), ct).ConfigureAwait(false);
            return;
        }

        var result = await HostProcess.RunAsync(new HostProcessRequest("tar", ["-xzf", archivePath, "-C", destinationDir]), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"tar -xzf exited with code {result.ExitCode}: {result.Error.Trim()}");
        }
    }
}
