using System.IO.Compression;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.AI.Models;
using IntoChat.Telemetry;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

/// <summary>
/// Signed, SHA-256 verified <c>.intochat-pack</c> offline model bundle codec using Ed25519
/// signatures and source-generated <see cref="AiContractsJson"/> (100% Native-AOT compatible).
/// </summary>
internal static class OfflinePackCodec
{
    public static async Task<string> ExportAsync(
        ModelManifest manifest,
        string sourceModelDir,
        string destinationPackPath,
        Ed25519PrivateKeyParameters? signingKey = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceModelDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPackPath);

        if (!OfficialModelCatalog.TryVerifyManifest(manifest, out var manifestError))
        {
            throw new InvalidOperationException(manifestError ?? "Manifest failed supply-chain verification.");
        }

        var key = signingKey ?? GenerateEphemeralKey();
        var pub = key.GeneratePublicKey();
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, AiContractsJson.Default.ModelManifest);

        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, key);
        signer.BlockUpdate(manifestBytes, 0, manifestBytes.Length);
        var signature = signer.GenerateSignature();

        var parentDir = Path.GetDirectoryName(Path.GetFullPath(destinationPackPath));
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        var tempPack = destinationPackPath + ".tmp";
        await using (var fs = new FileStream(tempPack, FileMode.Create, FileAccess.Write, FileShare.None, 65_536, useAsync: true))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
        {
            await WriteEntryAsync(zip, "manifest.json", manifestBytes, ct);
            await WriteEntryAsync(zip, "manifest.sig", signature, ct);
            await WriteEntryAsync(zip, "publisher.pub", pub.GetEncoded(), ct);

            foreach (var artifact in manifest.Artifacts)
            {
                ct.ThrowIfCancellationRequested();
                var artifactPath = Path.Combine(sourceModelDir, artifact.FileName);
                if (!File.Exists(artifactPath))
                {
                    throw new FileNotFoundException($"Artifact '{artifact.FileName}' not found in '{sourceModelDir}'.", artifactPath);
                }

                var entry = zip.CreateEntry($"artifacts/{artifact.FileName}", CompressionLevel.NoCompression);
                await using var entryStream = entry.Open();
                await using var src = File.OpenRead(artifactPath);
                await src.CopyToAsync(entryStream, ct);
            }
        }

        File.Move(tempPack, destinationPackPath, overwrite: true);
        return destinationPackPath;
    }

    public static async Task<ModelManifest> ImportAsync(
        string packFilePath,
        ResumableCasDownloader downloader,
        Ed25519PublicKeyParameters? trustedPublicKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packFilePath);
        ArgumentNullException.ThrowIfNull(downloader);
        if (!File.Exists(packFilePath))
        {
            throw new FileNotFoundException($"Offline pack '{packFilePath}' not found.", packFilePath);
        }

        await using var fs = new FileStream(packFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65_536, useAsync: true);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

        var manifestBytes = await ReadEntryBytesAsync(zip, "manifest.json", ct);
        var signature = await ReadEntryBytesAsync(zip, "manifest.sig", ct);
        var pubBytes = await ReadEntryBytesAsync(zip, "publisher.pub", ct);

        var verifyKey = trustedPublicKey ?? new Ed25519PublicKeyParameters(pubBytes, 0);
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, verifyKey);
        verifier.BlockUpdate(manifestBytes, 0, manifestBytes.Length);
        if (!verifier.VerifySignature(signature))
        {
            throw new InvalidDataException("ed25519_signature_invalid: Offline pack signature verification failed.");
        }

        var manifest = JsonSerializer.Deserialize(manifestBytes, AiContractsJson.Default.ModelManifest)
            ?? throw new InvalidDataException("Offline pack manifest.json could not be deserialized.");
        if (!OfficialModelCatalog.TryVerifyManifest(manifest, out var error))
        {
            throw new InvalidDataException(error ?? "Offline pack manifest failed supply-chain policy.");
        }

        var targetDir = downloader.ResolveModelDirectory(manifest.Id);
        Directory.CreateDirectory(targetDir);

        foreach (var artifact in manifest.Artifacts)
        {
            ct.ThrowIfCancellationRequested();
            var entry = zip.GetEntry($"artifacts/{artifact.FileName}")
                ?? throw new InvalidDataException($"Offline pack missing artifact '{artifact.FileName}'.");

            var finalPath = Path.Combine(targetDir, artifact.FileName);
            var partPath = finalPath + ".part";
            await using (var entryStream = entry.Open())
            await using (var outStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65_536, useAsync: true))
            {
                await entryStream.CopyToAsync(outStream, ct);
            }

            var actualSha = await ResumableCasDownloader.ComputeSha256HexAsync(partPath, ct);
            if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partPath);
                throw new InvalidDataException($"sha256_mismatch: Offline pack artifact '{artifact.FileName}' expected {artifact.Sha256}, got {actualSha}.");
            }

            IntoChatTelemetry.ProvisionerSha256Verified.Add(1);
            File.Move(partPath, finalPath, overwrite: true);
        }

        return manifest;
    }

    private static Ed25519PrivateKeyParameters GenerateEphemeralKey()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return (Ed25519PrivateKeyParameters)gen.GenerateKeyPair().Private;
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, byte[] bytes, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, ct);
    }

    private static async Task<byte[]> ReadEntryBytesAsync(ZipArchive zip, string name, CancellationToken ct)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"Offline pack missing required entry '{name}'.");
        await using var stream = entry.Open();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return ms.ToArray();
    }
}
