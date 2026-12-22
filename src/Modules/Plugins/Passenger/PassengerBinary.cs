using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using IntoChat.OS.Capabilities.Http;

namespace IntoChat.OS.Modules.Passenger;

public sealed class PassengerBinary(IEgress? egress = null, string? installRoot = null)
{
    public const string Version = IPassengerIde.PinnedVersion;
    public const string HttpClientName = "passenger.release";
    public const string BinaryEnvVar = "PASSENGER_BIN";
    public static readonly string[] DownloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];
    private const int MaxRedirects = 4;

    internal sealed record ReleaseAsset(string Rid, string ArchiveName, string Sha256, string RelativeExecutable);

    internal static readonly IReadOnlyDictionary<string, ReleaseAsset> Assets = new Dictionary<string, ReleaseAsset>(StringComparer.OrdinalIgnoreCase)
    {
        ["win-x64"] = new("win-x64", "Passenger-windows-x64-portable.zip", "2b9a69fb55902893e31d873b0c638e8fa3e35066e7aebfcacf7d36f677bacdd0", "Passenger.exe"),
        ["win-arm64"] = new("win-arm64", "Passenger-windows-arm64-portable.zip", "bf60bf06c47bd2a70c8f485c75c366502b7d158f02f2c4025a6b396624cb676c", "Passenger.exe"),
        ["osx-arm64"] = new("osx-arm64", "Passenger-macos-arm64.zip", "2fd1685db6799463b4b99db740f312bf60c30ca6e6f77966842f9b60bcf9ec2e", "Passenger.app/Contents/MacOS/Passenger"),
        ["osx-x64"] = new("osx-x64", "Passenger-macos-x64.zip", "1890e59c12649a8fc4932c961a525f8c0572451bca842c62db742d78a7c455e2", "Passenger.app/Contents/MacOS/Passenger"),
        ["linux-x64"] = new("linux-x64", "Passenger-linux-x64.tar.gz", "c020014f8e1c684332acfad1936bb2dc884d2b189ab2fb13a4e7f810041770b2", "Passenger"),
        ["linux-arm64"] = new("linux-arm64", "Passenger-linux-arm64.tar.gz", "1324855737e819f1be5e6a121395327b5d563eba6c73db17580af849eb7b6384", "Passenger"),
    };

    public string ToolsDirectory => string.IsNullOrWhiteSpace(installRoot)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "tools", "passenger")
        : Path.GetFullPath(installRoot);

    public static string? TryFindInstalled(string? customToolsDir = null)
    {
        var envBin = Environment.GetEnvironmentVariable(BinaryEnvVar);
        if (!string.IsNullOrWhiteSpace(envBin) && File.Exists(envBin.Trim())) { return Path.GetFullPath(envBin.Trim()); }
        foreach (var candidate in EnumerateInstalledCandidates(customToolsDir))
        {
            if (File.Exists(candidate)) { return Path.GetFullPath(candidate); }
        }
        return TryFindOnPath(OperatingSystem.IsWindows() ? "Passenger.exe" : "Passenger");
    }

    public async Task<string> EnsureExecutableAsync(CancellationToken ct = default)
    {
        if (TryFindInstalled(ToolsDirectory) is { } existing) { return existing; }
        var asset = AssetForCurrentPlatform() ?? throw new PlatformNotSupportedException("Passenger IDE has no release archive for this platform.");
        var ridFolder = Path.Combine(ToolsDirectory, Version, asset.Rid);
        Directory.CreateDirectory(ridFolder);
        var exePath = FindExtractedExecutable(ridFolder, asset.RelativeExecutable);
        if (exePath is not null && File.Exists(exePath)) { return exePath; }
        var archivePath = Path.Combine(ridFolder, asset.ArchiveName);
        if (!await VerifySha256Async(archivePath, asset.Sha256, ct).ConfigureAwait(false))
        {
            DeleteIfExists(archivePath);
            await DownloadArchiveAsync(asset.ArchiveName, archivePath, ct).ConfigureAwait(false);
            if (!await VerifySha256Async(archivePath, asset.Sha256, ct).ConfigureAwait(false))
            {
                DeleteIfExists(archivePath);
                throw new InvalidDataException($"Downloaded {asset.ArchiveName} failed SHA-256 verification.");
            }
        }
        await ExtractArchiveAsync(archivePath, ridFolder, ct).ConfigureAwait(false);
        DeleteIfExists(archivePath);
        var resolved = FindExtractedExecutable(ridFolder, asset.RelativeExecutable)
            ?? throw new FileNotFoundException($"Extracted Passenger archive in '{ridFolder}' did not contain '{asset.RelativeExecutable}'.");
        EnsureUnixExecutable(resolved);
        return resolved;
    }

    internal static ReleaseAsset? AssetForCurrentPlatform(OSPlatform? platform = null, Architecture? architecture = null)
    {
        var arch = architecture ?? RuntimeInformation.OSArchitecture;
        bool Is(OSPlatform os) => platform is { } p ? p == os : RuntimeInformation.IsOSPlatform(os);
        var rid = Is(OSPlatform.Windows) ? (arch == Architecture.Arm64 ? "win-arm64" : "win-x64")
            : Is(OSPlatform.OSX) ? (arch == Architecture.Arm64 ? "osx-arm64" : "osx-x64")
            : Is(OSPlatform.Linux) ? (arch == Architecture.Arm64 ? "linux-arm64" : "linux-x64")
            : null;
        return rid is not null && Assets.TryGetValue(rid, out var asset) ? asset : null;
    }

    private static IEnumerable<string> EnumerateInstalledCandidates(string? customToolsDir)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, "PassengerIDE", "current", "Passenger.exe");
            yield return Path.Combine(localAppData, "Programs", "Passenger", "Passenger.exe");
        }
        if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Passenger.app/Contents/MacOS/Passenger";
            if (!string.IsNullOrWhiteSpace(home)) { yield return Path.Combine(home, "Applications", "Passenger.app", "Contents", "MacOS", "Passenger"); }
        }
        if (OperatingSystem.IsLinux() && !string.IsNullOrWhiteSpace(home))
        {
            yield return Path.Combine(home, ".local", "share", "PassengerIDE", "current", "Passenger");
            yield return "/usr/local/bin/Passenger";
            yield return "/usr/bin/Passenger";
        }
        var toolsRoot = string.IsNullOrWhiteSpace(customToolsDir)
            ? Path.Combine(home, ".intochat", "tools", "passenger")
            : customToolsDir;
        if (AssetForCurrentPlatform() is { } asset)
        {
            var stagedDir = Path.Combine(toolsRoot, Version, asset.Rid);
            if (FindExtractedExecutable(stagedDir, asset.RelativeExecutable) is { } staged) { yield return staged; }
        }
    }

    private static string? FindExtractedExecutable(string ridFolder, string relativeExecutable)
    {
        if (!Directory.Exists(ridFolder)) { return null; }
        var direct = Path.Combine(ridFolder, relativeExecutable.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(direct)) { return direct; }
        var fileName = Path.GetFileName(relativeExecutable);
        return Directory.EnumerateFiles(ridFolder, fileName, SearchOption.AllDirectories).FirstOrDefault();
    }

    private static string? TryFindOnPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) { return null; }
        foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(segment, exeName);
            if (File.Exists(candidate)) { return candidate; }
        }
        return null;
    }

    internal static async Task<bool> VerifySha256Async(string path, string expectedHex, CancellationToken ct)
    {
        if (!File.Exists(path) || expectedHex.Length != 64) { return false; }
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(expectedHex));
    }

    private async Task DownloadArchiveAsync(string archiveName, string destinationPath, CancellationToken ct)
    {
        var url = new Uri($"https://github.com/Zaneris/passenger/releases/download/{Version}/{archiveName}");
        var client = (egress ?? Egress.PublicOnly).Client(HttpClientName);
        var partial = destinationPath + ".partial";
        await Egress.Follow(
            client,
            url,
            static target => target.Scheme == Uri.UriSchemeHttps && DownloadHosts.Contains(target.Host, StringComparer.OrdinalIgnoreCase),
            MaxRedirects,
            async (_, response) =>
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(partial);
                await response.Content.CopyToAsync(file, ct).ConfigureAwait(false);
                return 0;
            },
            ct).ConfigureAwait(false);
        File.Move(partial, destinationPath, overwrite: true);
    }

    private static async Task ExtractArchiveAsync(string archivePath, string destinationDir, CancellationToken ct)
    {
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archivePath, destinationDir, overwriteFiles: true);
            return;
        }
        await using var file = File.OpenRead(archivePath);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await TarFile.ExtractToDirectoryAsync(gzip, destinationDir, overwriteFiles: true, cancellationToken: ct).ConfigureAwait(false);
    }

    private static void EnsureUnixExecutable(string exePath)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(exePath))
        {
            File.SetUnixFileMode(exePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) { File.Delete(path); }
    }
}
