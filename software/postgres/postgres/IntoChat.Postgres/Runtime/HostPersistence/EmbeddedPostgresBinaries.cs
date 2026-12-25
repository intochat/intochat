using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Host.Persistence;

internal static class EmbeddedPostgresBinaries
{
    public const string Version = "17.5.0";
    private const string MavenBase = "https://repo1.maven.org/maven2/io/zonky/test/postgres";

    public static async Task<string> EnsureBinariesAsync(IConfiguration? configuration, CancellationToken ct)
    {
        var configured = configuration?["INTOCHAT_POSTGRES_BIN_DIR"] ?? Environment.GetEnvironmentVariable("INTOCHAT_POSTGRES_BIN_DIR");
        if (!string.IsNullOrWhiteSpace(configured) && System.IO.Directory.Exists(configured))
        {
            return configured.Trim();
        }

        var (rid, artifact, expectedSha256) = ResolvePlatformArtifact();
        var rootCache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".intochat", "software", "postgres", "postgres", Version, rid);
        var binDir = Path.Combine(rootCache, "bin");
        if (File.Exists(Path.Combine(binDir, ExecutableName("postgres"))))
        {
            return binDir;
        }

        await DownloadAndExtractLockedAsync(rootCache, artifact, expectedSha256, ct).ConfigureAwait(false);
        return binDir;
    }

    public static string ExecutableName(string baseName)
        => OperatingSystem.IsWindows() ? baseName + ".exe" : baseName;

    private static (string Rid, string Artifact, string Sha256) ResolvePlatformArtifact()
    {
        var arch = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsWindows() && arch == Architecture.X64)
        {
            return ("win-x64", "embedded-postgres-binaries-windows-amd64", "06ced3b3267c569ffb3f85544aac0075926dd81bf78bd5247abb1aa9fe994d6b");
        }
        if (OperatingSystem.IsLinux() && arch == Architecture.X64)
        {
            return ("linux-x64", "embedded-postgres-binaries-linux-amd64", "646f3269075d1a23904127374e3cdbcef96beb32979fedee25d835877400fcbe");
        }
        if (OperatingSystem.IsLinux() && arch == Architecture.Arm64)
        {
            return ("linux-arm64", "embedded-postgres-binaries-linux-arm64v8", "e02f27ff50ff2d90b6541d54f3f108505aacd84ea53c2890e976a684bfea2752");
        }
        if (OperatingSystem.IsMacOS() && arch == Architecture.Arm64)
        {
            return ("osx-arm64", "embedded-postgres-binaries-darwin-arm64v8", "e9d3398e10c2ec926395498b03e75ad1a24eeaed82895e756a7e173b202cf6de");
        }

        throw new PlatformNotSupportedException($"Embedded PostgreSQL {Version} has no pinned binary for {RuntimeInformation.OSDescription} ({arch}).");
    }

    private static async Task DownloadAndExtractLockedAsync(string targetDir, string artifact, string expectedSha256, CancellationToken ct)
    {
        var parentDir = Path.GetDirectoryName(targetDir)!;
        _ = System.IO.Directory.CreateDirectory(parentDir);
        var lockPath = Path.Combine(parentDir, ".install.lock");
        using var lockStream = await AcquireFileLockAsync(lockPath, ct).ConfigureAwait(false);
        if (File.Exists(Path.Combine(targetDir, "bin", ExecutableName("postgres"))))
        {
            return;
        }

        var tempWork = Path.Combine(Path.GetTempPath(), $"ic-pg-stage-{Guid.NewGuid():N}");
        _ = System.IO.Directory.CreateDirectory(tempWork);
        try
        {
            var jarPath = Path.Combine(tempWork, $"{artifact}-{Version}.jar");
            await DownloadVerifiedJarAsync($"{MavenBase}/{artifact}/{Version}/{artifact}-{Version}.jar", jarPath, expectedSha256, ct).ConfigureAwait(false);
            var txzPath = ExtractTxzFromJar(jarPath, tempWork);
            var extractedDir = Path.Combine(tempWork, "extracted");
            _ = System.IO.Directory.CreateDirectory(extractedDir);
            await ExtractTarXzAsync(txzPath, extractedDir, ct).ConfigureAwait(false);
            if (System.IO.Directory.Exists(targetDir)) { System.IO.Directory.Delete(targetDir, recursive: true); }
            System.IO.Directory.Move(extractedDir, targetDir);
        }
        finally
        {
            TryDeleteDirectory(tempWork);
        }
    }

    private static async Task<FileStream> AcquireFileLockAsync(string lockPath, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task DownloadVerifiedJarAsync(string url, string destinationPath, string expectedSha256, CancellationToken ct)
    {
        using var http = IntoChat.Capabilities.Http.Egress.InvokerClient(
            new SocketsHttpHandler { AllowAutoRedirect = true },
            disposeHandler: true,
            timeout: TimeSpan.FromMinutes(3));
        var bytes = await http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
        var actualSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"SHA-256 mismatch for '{url}': expected {expectedSha256}, got {actualSha}.");
        }
        await File.WriteAllBytesAsync(destinationPath, bytes, ct).ConfigureAwait(false);
    }

    private static string ExtractTxzFromJar(string jarPath, string tempWork)
    {
        using var archive = ZipFile.OpenRead(jarPath);
        var entry = archive.Entries.FirstOrDefault(static e => e.FullName.EndsWith(".txz", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"No .txz archive found inside '{jarPath}'.");
        var txzPath = Path.Combine(tempWork, entry.Name);
        entry.ExtractToFile(txzPath, overwrite: true);
        return txzPath;
    }

    private static async Task ExtractTarXzAsync(string txzPath, string destinationDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("tar")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-xf");
        psi.ArgumentList.Add(txzPath);
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(destinationDir);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start system 'tar' for PostgreSQL extraction.");
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"tar -xf failed ({proc.ExitCode}): {err}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (System.IO.Directory.Exists(path)) { System.IO.Directory.Delete(path, recursive: true); }
        }
        catch (IOException ex)
        {
            Trace.TraceWarning("Temporary Postgres staging cleanup skipped: {0}", ex.Message);
        }
    }
}
