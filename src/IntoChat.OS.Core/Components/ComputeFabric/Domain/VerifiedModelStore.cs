using System.Security.Cryptography;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.ComputeFabric.Domain;

/// <summary>
/// Confined atomic staging-to-readonly model blob store (<c>/var/lib/intochat/models-staging</c> -&gt; <c>/var/lib/intochat/models</c>):
/// <list type="number">
/// <item>Verifies complete <c>SHA-256</c> digest against the manifest BEFORE any model bytes become visible inside <c>intochat-gpu-ns</c>.</item>
/// <item>Confines all target paths exclusively through <see cref="PathConfinement"/> (<c>RequireNoLinks</c>), deleting corrupt staging files immediately on digest mismatch.</item>
/// </list>
/// </summary>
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
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingFilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Hex);

        var normalizedExpected = expectedSha256Hex.Trim().ToLowerInvariant();
        if (normalizedExpected.StartsWith("sha256:", StringComparison.Ordinal))
        {
            normalizedExpected = normalizedExpected["sha256:".Length..];
        }

        if (normalizedExpected.Length != 64 || !normalizedExpected.All(static c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
        {
            throw new ArgumentException("Expected model SHA-256 digest must be 64 hexadecimal characters.", nameof(expectedSha256Hex));
        }

        Directory.CreateDirectory(_stagingRoot);
        Directory.CreateDirectory(_verifiedReadOnlyRoot);
        PathConfinement.RequireNoLinks(_stagingRoot);
        PathConfinement.RequireNoLinks(_verifiedReadOnlyRoot);

        var confinedStagingFile = PathConfinement.Resolve([_stagingRoot], stagingFilePath);
        PathConfinement.RequireNoLinks(confinedStagingFile);
        if (!File.Exists(confinedStagingFile))
        {
            throw new FileNotFoundException("Model staging file does not exist.", confinedStagingFile);
        }

        byte[] actualHashBytes;
        await using (var stream = new FileStream(confinedStagingFile, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        {
            actualHashBytes = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        }

        var actualHex = Convert.ToHexStringLower(actualHashBytes);
        if (!CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(actualHex),
                System.Text.Encoding.ASCII.GetBytes(normalizedExpected)))
        {
            // Immediately purge corrupt or tampered staging payload so it can NEVER enter /var/lib/intochat/models
            File.Delete(confinedStagingFile);
            throw new CryptographicException($"Model blob SHA-256 mismatch: expected '{normalizedExpected}', computed '{actualHex}'. Staging blob deleted.");
        }

        var candidateDestination = targetRelativePath.ResolveUnder(_verifiedReadOnlyRoot);
        var destinationDir = Path.GetDirectoryName(candidateDestination)!;
        Directory.CreateDirectory(destinationDir);
        var confinedDestinationDir = PathConfinement.Resolve([_verifiedReadOnlyRoot], destinationDir);
        PathConfinement.RequireNoLinks(confinedDestinationDir);

        var confinedDestination = PathConfinement.Resolve([_verifiedReadOnlyRoot], candidateDestination);
        File.Move(confinedStagingFile, confinedDestination, overwrite: true);
        return confinedDestination;
    }
}
