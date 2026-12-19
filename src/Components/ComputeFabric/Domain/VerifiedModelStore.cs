using System.Security.Cryptography;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.ComputeFabric.Domain;

public sealed class VerifiedModelStore
{
    private readonly string _stagingRoot;
    private readonly string _verifiedReadOnlyRoot;

    public VerifiedModelStore(
        string verifiedReadOnlyRoot = "/var/lib/intochat/models",
        string? stagingRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedReadOnlyRoot);
        _verifiedReadOnlyRoot = PathConfinement.Normalize(verifiedReadOnlyRoot);
        _stagingRoot = PathConfinement.Normalize(stagingRoot ?? (_verifiedReadOnlyRoot + "-staging"));
    }

    public string VerifiedReadOnlyRoot => _verifiedReadOnlyRoot;

    public string StagingRoot => _stagingRoot;

    public async Task<string> CommitVerifiedModelBlobAsync(
        string stagingFilePath,
        string expectedSha256Hex,
        SafeRelativePath targetRelativePath,
        CancellationToken ct = default)
    {
        var normalizedExpected = NormalizeExpectedSha256(expectedSha256Hex);
        var confinedStagingFile = PrepareAndVerifyStagingFile(stagingFilePath);

        byte[] actualHashBytes;
        await using (var stream = new FileStream(confinedStagingFile, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        {
            actualHashBytes = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        }

        VerifyDigestOrDelete(confinedStagingFile, actualHashBytes, normalizedExpected);
        var confinedDestination = PrepareDestinationPath(targetRelativePath);
        File.Move(confinedStagingFile, confinedDestination, overwrite: true);
        return confinedDestination;
    }

    private static string NormalizeExpectedSha256(string expectedSha256Hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Hex);
        var normalized = expectedSha256Hex.Trim().ToLowerInvariant();
        if (normalized.StartsWith("sha256:", StringComparison.Ordinal))
        {
            normalized = normalized["sha256:".Length..];
        }

        if (normalized.Length != 64 || !normalized.All(static c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
        {
            throw new ArgumentException("Expected model SHA-256 digest must be 64 hexadecimal characters.", nameof(expectedSha256Hex));
        }

        return normalized;
    }

    private string PrepareAndVerifyStagingFile(string stagingFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingFilePath);
        _ = Directory.CreateDirectory(_stagingRoot);
        _ = Directory.CreateDirectory(_verifiedReadOnlyRoot);
        PathConfinement.RequireNoLinks(_stagingRoot);
        PathConfinement.RequireNoLinks(_verifiedReadOnlyRoot);

        var confinedStagingFile = PathConfinement.Resolve([_stagingRoot], stagingFilePath);
        PathConfinement.RequireNoLinks(confinedStagingFile);
        if (!File.Exists(confinedStagingFile))
        {
            throw new FileNotFoundException("Model staging file does not exist.", confinedStagingFile);
        }

        return confinedStagingFile;
    }

    private static void VerifyDigestOrDelete(string confinedStagingFile, byte[] actualHashBytes, string normalizedExpected)
    {
        var actualHex = Convert.ToHexStringLower(actualHashBytes);
        if (!CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(actualHex),
                System.Text.Encoding.ASCII.GetBytes(normalizedExpected)))
        {
            File.Delete(confinedStagingFile);
            throw new CryptographicException($"Model blob SHA-256 mismatch: expected '{normalizedExpected}', computed '{actualHex}'. Staging blob deleted.");
        }
    }

    private string PrepareDestinationPath(SafeRelativePath targetRelativePath)
    {
        var candidateDestination = targetRelativePath.ResolveUnder(_verifiedReadOnlyRoot);
        var destinationDir = Path.GetDirectoryName(candidateDestination)!;
        _ = Directory.CreateDirectory(destinationDir);
        var confinedDestinationDir = PathConfinement.Resolve([_verifiedReadOnlyRoot], destinationDir);
        PathConfinement.RequireNoLinks(confinedDestinationDir);
        return PathConfinement.Resolve([_verifiedReadOnlyRoot], candidateDestination);
    }
}
