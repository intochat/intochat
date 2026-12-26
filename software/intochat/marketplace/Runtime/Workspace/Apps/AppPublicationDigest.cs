using IntoChat.Sdk.Sandbox.Apps;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal static class AppPublicationDigest
{
    public static string Of(SoftwareAppPackage bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var manifestJson = JsonSerializer.Serialize(bundle.Manifest, WorkspaceJsonContext.Default.SoftwareScreenSpec);
        var files = bundle.Files
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => new DigestFileWire(pair.Key, pair.Value))
            .ToArray();
        var envelope = new DigestEnvelopeWire(manifestJson, bundle.Spec, files);
        var json = JsonSerializer.Serialize(envelope, WorkspaceJsonContext.Default.DigestEnvelopeWire);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}

internal sealed record DigestFileWire(string Key, string Value);

internal sealed record DigestEnvelopeWire(string Manifest, string Spec, DigestFileWire[] Files);
