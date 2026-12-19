using System.Diagnostics;

namespace DigitalBrain.Testing;

public sealed class TempDirectory : IDisposable
{
    private const int DefaultMaxAttempts = 10;
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(150);

    private static readonly EnumerationOptions ClearAttributesOptions = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
    };

    public TempDirectory(string prefix = "db-test-", bool create = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        if (create)
        {
            Directory.CreateDirectory(Path);
        }
    }

    public string Path { get; }

    public void Dispose() => DeleteIfPresent(Path);

    public override string ToString() => Path;

    public static void DeleteIfPresent(string? path, int maxAttempts = DefaultMaxAttempts)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        var attempts = Math.Max(1, maxAttempts);
        using var pause = new ManualResetEventSlim(initialState: false);
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < attempts - 1)
            {
                ClearReadOnlyAttributes(path);
                pause.Wait(DefaultRetryDelay);
            }
        }
    }

    private static void ClearReadOnlyAttributes(string root)
    {
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", ClearAttributesOptions))
            {
                ClearFileReadOnly(entry);
            }

            ClearFileReadOnly(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceInformation($"Transient lock clearing attributes under '{root}': {ex.Message}");
        }
    }

    private static void ClearFileReadOnly(string entry)
    {
        try
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceInformation($"Transient lock clearing read-only attribute on '{entry}': {ex.Message}");
        }
    }
}
