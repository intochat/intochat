using System.Security.Cryptography;
using System.Text;
using IntoChat.AI.Resonance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Knowledge;

public sealed class FileSystemGraphBCsrStore : IGraphBCsrStore
{
    private readonly string _rootDirectory;

    [ActivatorUtilitiesConstructor]
    public FileSystemGraphBCsrStore(IOptions<KnowledgeOptions>? options = null)
        : this(ResolveDirectory(options?.Value.CsrStoreDirectory))
    {
    }

    public FileSystemGraphBCsrStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory.Trim());
    }

    public async ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_rootDirectory);

        var targetPath = GetSnapshotPath(brain);
        var tempPath = Path.Combine(_rootDirectory, $"{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                await stream.WriteAsync(payload, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }

            throw;
        }
    }

    public async ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var targetPath = GetSnapshotPath(brain);
        if (!File.Exists(targetPath))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false);
    }

    public static string ResolveSnapshotPath(string rootDirectory, BrainId brain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(brain.Value)));
        return Path.Combine(Path.GetFullPath(rootDirectory.Trim()), $"{hash}.gbcs");
    }

    private string GetSnapshotPath(BrainId brain) => ResolveSnapshotPath(_rootDirectory, brain);

    private static string ResolveDirectory(string? configuredDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            return configuredDirectory.Trim();
        }

        var intoChatHome = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        if (!string.IsNullOrWhiteSpace(intoChatHome))
        {
            return Path.Combine(intoChatHome.Trim(), "data", "knowledge", "csr");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "IntoChat", "data", "knowledge", "csr");
    }
}
