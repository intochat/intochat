using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Capabilities.Http;

namespace IntoChat.OS.Host.Webhooks;

// The pinned cloudflared release: one asset per platform with the SHA-256 Cloudflare published for it. The binary is fetched
// once into the cache folder, checked against the pin before it is kept, and checked again before every start; a file that
// does not match is deleted and fetched again, never run.
public sealed class CloudflaredBinary(IEgress egress, string directory)
{
    public const string Version = "2026.11.0";
    public const string HttpClientName = "cloudflared";

    // GitHub serves a release asset by redirecting to its asset storage; the download follows at most a few redirects, and only
    // among these hosts (the egress client itself follows none).
    public static readonly string[] DownloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];
    private const int MaxRedirects = 3;

    // The cache folder: the binary, the owner's switch and the pid record of the running tunnel.
    public string Folder => directory;

    // Asset name -> SHA-256 (hex), from the release notes of cloudflare/cloudflared 2026.11.0.
    internal static readonly IReadOnlyDictionary<string, string> Pins = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["cloudflared-windows-amd64.exe"] = "d5c1d82031da6253dcdcff64c944cd0fe063016edeb2e4fd088075fc9bd52d0a",
        ["cloudflared-windows-386.exe"] = "dbefbddfe99cf4b6d0fc3bd1b8a7b120d5d207a33e3669b95116f4aa7c130062",
        ["cloudflared-linux-amd64"] = "51f7c68b57ed7269164075d7e789efce5b59355982f06392deeb037d982a51fd",
        ["cloudflared-linux-arm64"] = "abe54a006acf9faf2d19ee9d953cb0d0804e92f59c5382a162e57b84d086f56f",
        ["cloudflared-darwin-amd64.tgz"] = "be6be8d4aa0c3ff66917e265002fc9f702d42eae877edf495143f5b874c424af",
        ["cloudflared-darwin-arm64.tgz"] = "97e24268d9704a570fab276293028f3580ae2c7d5d2678621a4809e90f776a5e",
    };

    // The asset for this machine, or null where cloudflared publishes none.
    internal static string? AssetFor(OSPlatform? platform = null, Architecture? architecture = null)
    {
        var arch = architecture ?? RuntimeInformation.OSArchitecture;
        bool Is(OSPlatform os) => platform is { } chosen ? chosen == os : RuntimeInformation.IsOSPlatform(os);
        if (Is(OSPlatform.Windows)) { return arch == Architecture.X86 ? "cloudflared-windows-386.exe" : "cloudflared-windows-amd64.exe"; }
        if (Is(OSPlatform.Linux)) { return arch switch { Architecture.X64 => "cloudflared-linux-amd64", Architecture.Arm64 => "cloudflared-linux-arm64", _ => null }; }
        if (Is(OSPlatform.OSX)) { return arch switch { Architecture.X64 => "cloudflared-darwin-amd64.tgz", Architecture.Arm64 => "cloudflared-darwin-arm64.tgz", _ => null }; }
        return null;
    }

    // The verified executable's path, fetching it on first use.
    public async Task<string> AcquireAsync(CancellationToken cancellationToken)
    {
        var asset = AssetFor() ?? throw new PlatformNotSupportedException("cloudflared publishes no binary for this platform.");
        var folder = Path.Combine(directory, Version);
        Directory.CreateDirectory(folder);
        var archive = Path.Combine(folder, asset);
        var executable = asset.EndsWith(".tgz", StringComparison.Ordinal) ? Path.Combine(folder, "cloudflared") : archive;
        if (!await HoldsAsync(archive, Pins[asset], cancellationToken).ConfigureAwait(false))
        {
            File.Delete(archive);
            await DownloadAsync(asset, archive, cancellationToken).ConfigureAwait(false);
            if (!await HoldsAsync(archive, Pins[asset], cancellationToken).ConfigureAwait(false))
            {
                File.Delete(archive);
                throw new InvalidDataException($"The downloaded {asset} does not match its pinned SHA-256; it was deleted.");
            }

        }

        // The archive is the pinned artifact, verified above; the executable is extracted from it afresh on every start.
        if (executable != archive) { await ExtractAsync(archive, executable, cancellationToken).ConfigureAwait(false); }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return executable;
    }

    internal static async Task<bool> HoldsAsync(string path, string sha256, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) { return false; }
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(sha256));
    }

    private async Task DownloadAsync(string asset, string path, CancellationToken cancellationToken)
    {
        var url = new Uri($"https://github.com/cloudflare/cloudflared/releases/download/{Version}/{asset}");
        var client = egress.Client(HttpClientName);
        var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        for (var hops = 0; (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next; hops++)
        {
            response.Dispose();
            var target = next.IsAbsoluteUri ? next : new Uri(url, next);
            if (hops >= MaxRedirects || target.Scheme != Uri.UriSchemeHttps || !DownloadHosts.Contains(target.Host, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The {asset} download redirected somewhere it may not go.");
            }

            url = target;
            response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }

        using var _ = response;
        response.EnsureSuccessStatusCode();
        var partial = path + ".partial";
        await using (var file = File.Create(partial))
        {
            await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        File.Move(partial, path, overwrite: true);
    }

    private static async Task ExtractAsync(string archive, string executable, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(archive);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync(cancellationToken: cancellationToken).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && Path.GetFileName(entry.Name) == "cloudflared")
            {
                await entry.ExtractToFileAsync(executable, overwrite: true, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        throw new InvalidDataException("The cloudflared archive holds no cloudflared executable.");
    }
}
