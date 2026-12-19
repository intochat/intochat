using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.Apps;

internal static class AppPublicationDigest
{
    public static string Of(AppBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var manifestJson = JsonSerializer.Serialize(bundle.Manifest, WorkspaceJsonContext.Default.AppManifest);
        var files = bundle.Files
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => new DigestFileWire(pair.Key, pair.Value))
            .ToArray();
        var envelope = new DigestEnvelopeWire(bundle.Name, bundle.Version, manifestJson, bundle.Spec, files, bundle.CompiledType);
        var json = JsonSerializer.Serialize(envelope, WorkspaceJsonContext.Default.DigestEnvelopeWire);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}

internal sealed record DigestFileWire(string Key, string Value);

internal sealed record DigestEnvelopeWire(
    string Name,
    string Version,
    string Manifest,
    string Spec,
    DigestFileWire[] Files,
    string? CompiledType);
