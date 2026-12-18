using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Packages;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Result of fail-closed verification of a <c>.intochatpkg</c> or <c>.intochatkb</c> archive.</summary>
public sealed record PackageValidationResult(
    bool IsValid,
    PackageManifest? Manifest = null,
    string? ContentSha256 = null,
    bool RequiresConsent = false,
    string? Error = null)
{
    public static PackageValidationResult Ok(PackageManifest manifest, string sha256, bool requiresConsent)
        => new(true, manifest, sha256, requiresConsent);

    public static PackageValidationResult Fail(string error)
        => new(false, Error: error);
}

/// <summary>
/// Fail-closed validator for unified <c>.intochatpkg</c> archives:
/// enforces ZipSlip containment, 20 MiB CAS ceiling, SHA-256 + Ed25519 signature,
/// Vault/PII privacy scanning, <see cref="PeMetadataSafetyVerifier"/> (&lt;= 1 MiB),
/// <see cref="PackageSettingSchema"/> rules, and <see cref="AppConsent"/> requirements.
/// </summary>
public static class PackageArchiveValidator
{
    private const int Ed25519PublicKeyBytes = 32;
    private const int Ed25519SignatureBytes = 64;

    public static bool TryValidateZipEntryPath(string destinationRoot, string entryFullName, out string? resolvedPath, out string? error)
    {
        resolvedPath = null;
        error = null;

        if (string.IsNullOrWhiteSpace(entryFullName))
        {
            error = "Archive contains an empty entry path.";
            return false;
        }

        if (entryFullName.Contains('\0', StringComparison.Ordinal))
        {
            error = $"Archive entry '{entryFullName}' contains a NUL byte.";
            return false;
        }

        var normalizedRoot = Path.GetFullPath(destinationRoot);
        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            normalizedRoot += Path.DirectorySeparatorChar;
        }

        var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, entryFullName));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(normalizedRoot, comparison))
        {
            error = $"ZipSlip path traversal detected for archive entry '{entryFullName}'.";
            return false;
        }

        resolvedPath = candidate;
        return true;
    }

    public static bool ValidateZipContainment(ZipArchive archive, string destinationRoot, out string? error)
    {
        ArgumentNullException.ThrowIfNull(archive);
        error = null;

        foreach (var entry in archive.Entries)
        {
            if (!TryValidateZipEntryPath(destinationRoot, entry.FullName, out _, out error))
            {
                return false;
            }
        }

        return true;
    }

    public static byte[] ComputeCanonicalManifestPayload(PackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var unsignedManifest = manifest with
        {
            Publisher = manifest.Publisher with { Signature = "" },
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(unsignedManifest, PackageJsonContext.Default.PackageManifest);
        return SHA256.HashData(json);
    }

    public static string SignManifest(PackageManifest manifest, byte[] ed25519PrivateKeySeed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(ed25519PrivateKeySeed);

        var payload = ComputeCanonicalManifestPayload(manifest);
        var privateKey = new Ed25519PrivateKeyParameters(ed25519PrivateKeySeed, 0);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }

    public static bool VerifyManifestSignature(PackageManifest manifest, out string? error)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        error = null;

        if (manifest.Publisher is null
            || string.IsNullOrWhiteSpace(manifest.Publisher.Ed25519PublicKey)
            || string.IsNullOrWhiteSpace(manifest.Publisher.Signature))
        {
            error = "Package manifest is missing Ed25519 publisher public key or signature.";
            return false;
        }

        byte[] publicKeyBytes;
        byte[] signatureBytes;
        try
        {
            publicKeyBytes = Convert.FromBase64String(manifest.Publisher.Ed25519PublicKey);
            signatureBytes = Convert.FromBase64String(manifest.Publisher.Signature);
        }
        catch (FormatException ex)
        {
            error = $"Malformed Ed25519 base64 key or signature: {ex.Message}";
            return false;
        }

        if (publicKeyBytes.Length != Ed25519PublicKeyBytes || signatureBytes.Length != Ed25519SignatureBytes)
        {
            error = "Invalid Ed25519 public key (expected 32 bytes) or signature (expected 64 bytes).";
            return false;
        }

        var payload = ComputeCanonicalManifestPayload(manifest);
        var pubParams = new Ed25519PublicKeyParameters(publicKeyBytes, 0);
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, pubParams);
        verifier.BlockUpdate(payload, 0, payload.Length);
        if (!verifier.VerifySignature(signatureBytes))
        {
            error = "Package Ed25519 signature verification failed.";
            return false;
        }

        return true;
    }

    public static bool RequiresOwnerConsent(PackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.Requirements?.SemanticTypes is { Length: > 0 })
        {
            return true;
        }

        if (manifest.Requirements?.Connections is { Length: > 0 })
        {
            return true;
        }

        if (manifest.Requirements?.Sandbox?.AllowCSharpUnit == true)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(manifest.Contents?.SandboxAssembly))
        {
            return true;
        }

        return false;
    }

    public static PackageValidationResult ValidateArchive(
        byte[] archiveBytes,
        bool allowChunkedVfs = false,
        IOsKnowledgeIngestor? knowledgeIngestor = null)
    {
        ArgumentNullException.ThrowIfNull(archiveBytes);

        if (archiveBytes.Length == 0)
        {
            return PackageValidationResult.Fail("Package archive is empty.");
        }

        if (!allowChunkedVfs && archiveBytes.Length > PackageManifest.MaxCasPackageBytes)
        {
            return PackageValidationResult.Fail(
                $"Package archive ({archiveBytes.Length} bytes) exceeds the {PackageManifest.MaxCasPackageBytes} byte CAS limit.");
        }

        var contentSha256 = Convert.ToHexString(SHA256.HashData(archiveBytes)).ToLowerInvariant();
        var virtualRoot = Path.Combine(Path.GetTempPath(), "intochat-pkg-verify");

        using var ms = new MemoryStream(archiveBytes, writable: false);
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (InvalidDataException)
        {
            return PackageValidationResult.Fail("Package archive is not a valid ZIP container.");
        }

        using (archive)
        {
            if (!ValidateZipContainment(archive, virtualRoot, out var zipError))
            {
                return PackageValidationResult.Fail(zipError!);
            }

            var manifestEntry = archive.GetEntry(PackageManifest.ManifestFileName);
            if (manifestEntry is null)
            {
                return PackageValidationResult.Fail($"Package archive is missing '{PackageManifest.ManifestFileName}'.");
            }

            PackageManifest? manifest;
            string manifestJson;
            try
            {
                using var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8);
                manifestJson = reader.ReadToEnd();
                manifest = JsonSerializer.Deserialize(manifestJson, PackageJsonContext.Default.PackageManifest);
            }
            catch (JsonException ex)
            {
                return PackageValidationResult.Fail($"Malformed '{PackageManifest.ManifestFileName}': {ex.Message}");
            }

            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Version))
            {
                return PackageValidationResult.Fail("Package manifest must specify non-empty id and version.");
            }

            if (!VerifyManifestSignature(manifest, out var sigError))
            {
                return PackageValidationResult.Fail(sigError!);
            }

            if (manifest.SettingsSchema is { Entries.Length: > 0 })
            {
                foreach (var setting in manifest.SettingsSchema.Entries)
                {
                    var defResult = AppSettingsSchemaValidator.ValidateEntryDefinition(setting);
                    if (!defResult.IsValid)
                    {
                        return PackageValidationResult.Fail(defResult.Error!);
                    }
                }
            }

            var ingestor = knowledgeIngestor ?? new OsKnowledgeIngestor();
            var manifestEnvelope = new KnowledgeEnvelope(
                BrainId: "package-validation",
                SourceId: $"pkg:{manifest.Id}@{manifest.Version}",
                SourceKind: "package-manifest",
                Collection: "packages",
                Title: manifest.Title ?? manifest.Id,
                Text: manifestJson,
                OccurredAt: DateTimeOffset.UtcNow,
                Tags: [$"package:{manifest.Id}@{manifest.Version}"]);
            if (ingestor.IsBlockedByVaultOrPiiGate(manifestEnvelope, out var piiReason))
            {
                return PackageValidationResult.Fail($"Package manifest blocked by Vault/PII privacy gate: {piiReason}");
            }

            if (!string.IsNullOrWhiteSpace(manifest.Contents?.SandboxAssembly))
            {
                var peEntry = archive.GetEntry(manifest.Contents.SandboxAssembly);
                if (peEntry is null)
                {
                    return PackageValidationResult.Fail($"Declared sandboxAssembly '{manifest.Contents.SandboxAssembly}' not found in archive.");
                }

                if (peEntry.Length > PeMetadataSafetyVerifier.MaxAssemblyBytes)
                {
                    return PackageValidationResult.Fail(
                        $"Sandbox assembly '{manifest.Contents.SandboxAssembly}' ({peEntry.Length} bytes) exceeds {PeMetadataSafetyVerifier.MaxAssemblyBytes} byte PE ceiling.");
                }

                using var peStream = peEntry.Open();
                using var peBuffer = new MemoryStream();
                peStream.CopyTo(peBuffer);
                var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBuffer.ToArray());
                if (peViolations.Length > 0)
                {
                    return PackageValidationResult.Fail($"PeMetadataSafetyVerifier rejected '{manifest.Contents.SandboxAssembly}': {string.Join("; ", peViolations)}");
                }
            }

            return PackageValidationResult.Ok(manifest, contentSha256, RequiresOwnerConsent(manifest));
        }
    }
}
