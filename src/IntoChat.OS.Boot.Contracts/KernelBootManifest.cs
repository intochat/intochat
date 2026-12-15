using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Boot.Contracts;

/// <summary>
/// Typed, AOT-safe boot contract written by <c>IntoChat.OS.Desktop</c> and read by <c>IntoChat.OS.Kernel</c>,
/// replacing ad-hoc CLI/environment-variable string bags.
/// </summary>
public sealed record KernelBootManifest(
    string HomeDirectory,
    string MasterKey,
    string PresenceTokenFile,
    string PresenceTokenHash,
    int Port = 5080,
    bool AllowLanMobile = false,
    string? SocketPath = null,
    string? PortablePassphrase = null)
{
    public string BindUrl => AllowLanMobile ? $"http://0.0.0.0:{Port}" : $"http://127.0.0.1:{Port}";
    public string AuthPosture => AllowLanMobile ? "Paired" : "Open";

    public static void Write(string path, KernelBootManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(manifest);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
        var json = JsonSerializer.Serialize(manifest, KernelBootManifestJsonContext.Default.KernelBootManifest);
        File.WriteAllText(path, json);
    }

    public static KernelBootManifest Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize(json, KernelBootManifestJsonContext.Default.KernelBootManifest)
            ?? throw new InvalidDataException($"Invalid KernelBootManifest at '{path}'.");
    }

    public static KernelBootManifest ReadAndZeroize(string path)
    {
        var manifest = Read(path);
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 0)
            {
                ZeroizeFileContents(path, (int)Math.Min(info.Length, 16_384));
            }

            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not zeroize boot manifest '{0}': {1}", path, ex.Message);
        }

        return manifest;
    }

    private static void ZeroizeFileContents(string path, int length)
    {
        var zeros = new byte[length];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Write(zeros, 0, zeros.Length);
        fs.Flush(flushToDisk: true);
    }
}

[JsonSerializable(typeof(KernelBootManifest))]
[JsonSerializable(typeof(DesktopNetworkSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class KernelBootManifestJsonContext : JsonSerializerContext;

public sealed record DesktopNetworkSettings(bool AllowLanMobile = false)
{
    public const string FileName = "desktop.network.json";

    public static void Write(string runDirectory, DesktopNetworkSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(runDirectory);
        var path = Path.Combine(runDirectory, FileName);
        var json = JsonSerializer.Serialize(settings, KernelBootManifestJsonContext.Default.DesktopNetworkSettings);
        File.WriteAllText(path, json);
    }

    public static DesktopNetworkSettings ReadOrDefault(string runDirectory)
    {
        var path = Path.Combine(runDirectory, FileName);
        if (!File.Exists(path)) { return new DesktopNetworkSettings(); }
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, KernelBootManifestJsonContext.Default.DesktopNetworkSettings)
                ?? new DesktopNetworkSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new DesktopNetworkSettings();
        }
    }
}
