using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using IntoChat.Sdk.Connectors.Http;

namespace Zaneris.Software.Passenger.Internal;

internal sealed record PassengerRelease(string Archive, string Sha256, string Executable)
{
    public const string Version = "v0.5.14";

    private const string MacExecutable = "Passenger.app/Contents/MacOS/Passenger";

    public static PassengerRelease? ForThisComputer()
        => new[] { OSPlatform.Windows, OSPlatform.OSX, OSPlatform.Linux }.Where(RuntimeInformation.IsOSPlatform)
            .Select(static os => For(os, RuntimeInformation.OSArchitecture)).FirstOrDefault();

    public static PassengerRelease? For(OSPlatform os, Architecture architecture) => (os.ToString(), architecture) switch
    {
        ("WINDOWS", Architecture.X64) => new("Passenger-windows-x64-portable.zip", "db372fb65ae7dc3e96affee36ec2603815456aab82c79993e4774c190ddfe816", "Passenger.exe"),
        ("WINDOWS", Architecture.Arm64) => new("Passenger-windows-arm64-portable.zip", "4c74d7e23108aeb8ddc9d2054b37bb9099100bb2987eddb0f52b516fdf2680e8", "Passenger.exe"),
        ("OSX", Architecture.X64) => new("Passenger-macos-x64.zip", "08e16631274f0f8c60a2daa899e485da0769d8e672f84587b44e7e634e9fef35", MacExecutable),
        ("OSX", Architecture.Arm64) => new("Passenger-macos-arm64.zip", "41d8597184116e88688cf6635d6af05cc7d577c840bec3308691d6a2f80fd362", MacExecutable),
        ("LINUX", Architecture.X64) => new("Passenger-linux-x64.tar.gz", "c61732a2d1b174af938e3be4e03533a43f13e06679d5a85bb898c29be6ef0e94", "Passenger"),
        ("LINUX", Architecture.Arm64) => new("Passenger-linux-arm64.tar.gz", "3caa17ae03b15304a189bfa066e5a766f88315495d239690d0eaae61c0539caa", "Passenger"),
        _ => null,
    };
}

/// <summary>IntoChat's own copy of Passenger: one pinned release, checked against its hash and installed on first use.</summary>
internal sealed class PassengerBinary(IEgress egress, string root, PassengerRelease? release)
{
    public const string HttpClientName = "passenger.release";
    private const int MaxRedirects = 4;

    private static readonly string[] DownloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    private readonly Lock _gate = new();
    private Task<string>? _install;

    private string InstallFolder => Path.Combine(root, PassengerRelease.Version);

    public string? FindInstalled() => release is null ? null : FindExecutable(InstallFolder, release);

    /// <summary>The download outlives a caller that stops waiting, so a short client timeout never restarts it.</summary>
    public Task<string> EnsureInstalledAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_install is null or { IsFaulted: true } or { IsCanceled: true })
            {
                _install = Task.Run(InstallAsync, CancellationToken.None);
            }

            return _install.WaitAsync(ct);
        }
    }

    private async Task<string> InstallAsync()
    {
        if (release is null)
        {
            throw new PlatformNotSupportedException("Passenger has no release for this kind of computer.");
        }

        if (FindInstalled() is { } installed)
        {
            return installed;
        }

        var staging = Path.Combine(root, $".{PassengerRelease.Version}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            var archive = Path.Combine(staging, release.Archive);
            await DownloadAsync(archive).ConfigureAwait(false);
            await VerifyAsync(archive, release.Sha256).ConfigureAwait(false);

            var unpacked = Path.Combine(staging, "unpacked");
            await ExtractAsync(archive, unpacked).ConfigureAwait(false);
            var executable = FindExecutable(unpacked, release)
                ?? throw new InvalidDataException($"{release.Archive} does not contain {release.Executable}.");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute);
            }

            if (Directory.Exists(InstallFolder))
            {
                Directory.Delete(InstallFolder, recursive: true);
            }

            Directory.Move(unpacked, InstallFolder);
            return FindInstalled()!;
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private async Task DownloadAsync(string destination)
        => _ = await Egress.Follow(
            egress.Client(HttpClientName),
            new Uri($"https://github.com/Zaneris/passenger/releases/download/{PassengerRelease.Version}/{release!.Archive}"),
            static target => target.Scheme == Uri.UriSchemeHttps && DownloadHosts.Contains(target.Host, StringComparer.OrdinalIgnoreCase),
            MaxRedirects,
            async (_, response) =>
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(destination);
                await response.Content.CopyToAsync(file, CancellationToken.None).ConfigureAwait(false);
                return true;
            },
            CancellationToken.None).ConfigureAwait(false);

    private static async Task VerifyAsync(string archive, string sha256)
    {
        await using var file = File.OpenRead(archive);
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, CancellationToken.None).ConfigureAwait(false));
        if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{Path.GetFileName(archive)} does not match its published hash, so it was not installed.");
        }
    }

    private static async Task ExtractAsync(string archive, string destination)
    {
        Directory.CreateDirectory(destination);
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await ZipFile.ExtractToDirectoryAsync(archive, destination, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        await using var file = File.OpenRead(archive);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await TarFile.ExtractToDirectoryAsync(gzip, destination, overwriteFiles: false, CancellationToken.None).ConfigureAwait(false);
    }

    private static string? FindExecutable(string folder, PassengerRelease release)
    {
        var suffix = Path.DirectorySeparatorChar + release.Executable.Replace('/', Path.DirectorySeparatorChar);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, Path.GetFileName(suffix), SearchOption.AllDirectories)
                .FirstOrDefault(path => path.EndsWith(suffix, StringComparison.Ordinal))
            : null;
    }
}
