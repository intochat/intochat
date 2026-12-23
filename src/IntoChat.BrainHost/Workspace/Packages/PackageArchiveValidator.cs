using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.Apps.Packages;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.Modules.Apps;

public sealed record PackageValidationResult(
    bool IsValid,
    PackageManifest? Manifest = null,
    string? ContentSha256 = null,
    bool RequiresConsent = false,
    string? Error = null)
{
    public static PackageValidationResult Ok(PackageManifest manifest, string sha256, bool requiresConsent) => new(true, manifest, sha256, requiresConsent);
    public static PackageValidationResult Fail(string error) => new(false, Error: error);
}

public static partial class PackageArchiveValidator
{
    private const int Ed25519PublicKeyBytes = 32;
    private const int Ed25519SignatureBytes = 64;

    public static bool TryValidateZipEntryPath(string destinationRoot, string entryFullName, out string? resolvedPath, out string? error)
    {
        resolvedPath = null;
        if (string.IsNullOrWhiteSpace(entryFullName)) { error = "Archive contains an empty entry path."; return false; }
        if (entryFullName.Contains('\0', StringComparison.Ordinal)) { error = $"Archive entry '{entryFullName}' contains a NUL byte."; return false; }
        var normalizedRoot = Path.GetFullPath(destinationRoot);
        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar)) { normalizedRoot += Path.DirectorySeparatorChar; }
        var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, entryFullName));
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!candidate.StartsWith(normalizedRoot, cmp)) { error = $"ZipSlip path traversal detected for archive entry '{entryFullName}'."; return false; }
        resolvedPath = candidate;
        error = null;
        return true;
    }

    public static bool ValidateZipContainment(ZipArchive archive, string destinationRoot, out string? error)
    {
        ArgumentNullException.ThrowIfNull(archive);
        foreach (var entry in archive.Entries)
        {
            if (!TryValidateZipEntryPath(destinationRoot, entry.FullName, out _, out error)) { return false; }
        }
        error = null;
        return true;
    }

    public static byte[] ComputeCanonicalManifestPayload(PackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var unsigned = manifest with { Publisher = manifest.Publisher with { Signature = "" } };
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(unsigned, PackageJsonContext.Default.PackageManifest));
    }

    public static string SignManifest(PackageManifest manifest, byte[] ed25519PrivateKeySeed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(ed25519PrivateKeySeed);
        var payload = ComputeCanonicalManifestPayload(manifest);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(ed25519PrivateKeySeed, 0));
        signer.BlockUpdate(payload, 0, payload.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }

    public static bool VerifyManifestSignature(PackageManifest manifest, out string? error)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Publisher is null || string.IsNullOrWhiteSpace(manifest.Publisher.Ed25519PublicKey) || string.IsNullOrWhiteSpace(manifest.Publisher.Signature))
        {
            error = "Package manifest is missing Ed25519 publisher public key or signature.";
            return false;
        }
        byte[] pubBytes, sigBytes;
        try { pubBytes = Convert.FromBase64String(manifest.Publisher.Ed25519PublicKey); sigBytes = Convert.FromBase64String(manifest.Publisher.Signature); }
        catch (FormatException ex) { error = $"Malformed Ed25519 base64 key or signature: {ex.Message}"; return false; }
        if (pubBytes.Length != Ed25519PublicKeyBytes || sigBytes.Length != Ed25519SignatureBytes)
        { error = "Invalid Ed25519 public key (expected 32 bytes) or signature (expected 64 bytes)."; return false; }
        var payload = ComputeCanonicalManifestPayload(manifest);
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, new Ed25519PublicKeyParameters(pubBytes, 0));
        verifier.BlockUpdate(payload, 0, payload.Length);
        error = verifier.VerifySignature(sigBytes) ? null : "Package Ed25519 signature verification failed.";
        return error is null;
    }

    public static bool RequiresOwnerConsent(PackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return manifest.Requirements?.SemanticTypes is { Length: > 0 }
               || manifest.Requirements?.Connections is { Length: > 0 }
               || manifest.Requirements?.Sandbox?.AllowCSharpUnit == true
               || !string.IsNullOrWhiteSpace(manifest.Contents?.SandboxAssembly);
    }

    public static PackageValidationResult ValidateArchive(byte[] archiveBytes, bool allowChunkedVfs = false, IOsKnowledgeIngestor? knowledgeIngestor = null)
    {
        ArgumentNullException.ThrowIfNull(archiveBytes);
        if (archiveBytes.Length == 0) { return PackageValidationResult.Fail("Package archive is empty."); }
        if (!allowChunkedVfs && archiveBytes.Length > PackageManifest.MaxCasPackageBytes)
        { return PackageValidationResult.Fail($"Package archive ({archiveBytes.Length} bytes) exceeds the {PackageManifest.MaxCasPackageBytes} byte CAS limit."); }
        var sha256 = CanonicalSha256.Hex(archiveBytes);
        using var ms = new MemoryStream(archiveBytes, writable: false);
        ZipArchive archive;
        try { archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false); }
        catch (InvalidDataException) { return PackageValidationResult.Fail("Package archive is not a valid ZIP container."); }
        using (archive) { return ValidateArchiveEntries(archive, sha256, knowledgeIngestor); }
    }

    private static PackageValidationResult ValidateArchiveEntries(ZipArchive archive, string contentSha256, IOsKnowledgeIngestor? ingestor)
    {
        if (!ValidateZipContainment(archive, Path.Combine(Path.GetTempPath(), "intochat-pkg-verify"), out var zipErr))
        { return PackageValidationResult.Fail(zipErr!); }
        var manifestEntry = archive.GetEntry(PackageManifest.ManifestFileName);
        if (manifestEntry is null) { return PackageValidationResult.Fail($"Package archive is missing '{PackageManifest.ManifestFileName}'."); }
        if (!TryReadManifest(manifestEntry, out var manifest, out var manifestJson, out var readErr)) { return PackageValidationResult.Fail(readErr!); }
        if (!VerifyManifestSignature(manifest!, out var sigErr)) { return PackageValidationResult.Fail(sigErr!); }
        if (ValidateSettingsAndPrivacy(manifest!, manifestJson!, ingestor) is { } guardErr) { return PackageValidationResult.Fail(guardErr); }
        if (ValidateSandboxAssembly(archive, manifest!) is { } peErr) { return PackageValidationResult.Fail(peErr); }
        return PackageValidationResult.Ok(manifest!, contentSha256, RequiresOwnerConsent(manifest!));
    }

    private static bool TryReadManifest(ZipArchiveEntry entry, out PackageManifest? manifest, out string? manifestJson, out string? error)
    {
        manifest = null;
        manifestJson = null;
        try
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            manifestJson = reader.ReadToEnd();
            manifest = JsonSerializer.Deserialize(manifestJson, PackageJsonContext.Default.PackageManifest);
        }
        catch (JsonException ex) { error = $"Malformed '{PackageManifest.ManifestFileName}': {ex.Message}"; return false; }
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Version))
        { error = "Package manifest must specify non-empty id and version."; return false; }
        error = null;
        return true;
    }

    private static string? ValidateSettingsAndPrivacy(PackageManifest manifest, string manifestJson, IOsKnowledgeIngestor? ingestor)
    {
        foreach (var setting in manifest.SettingsSchema?.Entries ?? [])
        {
            var r = AppSettingsSchemaValidator.ValidateEntryDefinition(setting);
            if (!r.IsValid) { return r.Error; }
        }
        var envelope = new KnowledgeEnvelope("package-validation", $"pkg:{manifest.Id}@{manifest.Version}", "package-manifest",
            "packages", manifest.Title ?? manifest.Id, manifestJson, DateTimeOffset.UtcNow, Tags: [$"package:{manifest.Id}@{manifest.Version}"]);
        var blocked = ingestor is not null
            ? ingestor.IsBlockedByVaultOrPiiGate(envelope, out var reason)
            : IsBlockedByVaultOrPiiGate(envelope, out reason);
        return blocked ? $"Package manifest blocked by Vault/PII privacy gate: {reason}" : null;
    }

    internal static bool IsBlockedByVaultOrPiiGate(KnowledgeEnvelope envelope, out string? reason)
    {
        foreach (var value in new[] { envelope.Title, envelope.Text })
        {
            if (string.IsNullOrWhiteSpace(value)) { continue; }
            foreach (var token in BlockedTokens)
            {
                if (value.Contains(token, StringComparison.OrdinalIgnoreCase)) { reason = $"vault_or_secret:{token}"; return true; }
            }
            if (AwsAccessKeyRegex().IsMatch(value)) { reason = "secret:aws_access_key"; return true; }
            if (UsSsnRegex().IsMatch(value)) { reason = "pii:us_ssn"; return true; }
        }
        reason = null;
        return false;
    }

    private static readonly string[] BlockedTokens = ["pinvault://", "vault://", "-----BEGIN ", "sk-", "ghp_", "glpat-"];

    [GeneratedRegex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant)]
    private static partial Regex AwsAccessKeyRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex UsSsnRegex();

    private static string? ValidateSandboxAssembly(ZipArchive archive, PackageManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Contents?.SandboxAssembly)) { return null; }
        var peEntry = archive.GetEntry(manifest.Contents.SandboxAssembly);
        if (peEntry is null) { return $"Declared sandboxAssembly '{manifest.Contents.SandboxAssembly}' not found in archive."; }
        if (peEntry.Length > IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.MaxAssemblyBytes)
        { return $"Sandbox assembly '{manifest.Contents.SandboxAssembly}' ({peEntry.Length} bytes) exceeds {IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.MaxAssemblyBytes} byte PE ceiling."; }
        using var peStream = peEntry.Open();
        using var peBuffer = new MemoryStream();
        peStream.CopyTo(peBuffer);
        var violations = IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBuffer.ToArray());
        return violations.Length > 0 ? $"PeMetadataSafetyVerifier rejected '{manifest.Contents.SandboxAssembly}': {string.Join("; ", violations)}" : null;
    }
}
