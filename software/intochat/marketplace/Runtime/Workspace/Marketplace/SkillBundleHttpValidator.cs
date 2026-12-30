using IntoChat.Sdk.Sandbox.Marketplace;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class SkillBundleHttpValidator
{
    internal static async Task<byte[]?> ReadBoundedBodyAsync(Stream body, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var scratch = new byte[64 * 1024];
        long totalRead = 0;
        int read;
        while ((read = await body.ReadAsync(scratch, ct).ConfigureAwait(false)) > 0)
        {
            totalRead += read;
            if (totalRead > maxBytes) { return null; }
            buffer.Write(scratch, 0, read);
        }

        return buffer.ToArray();
    }

    internal static (SoftwareSkillPackage? Bundle, string? ExpectedDigest, IResult? Error) DeserializeAndVerify(
        byte[] payload,
        ISkillSignerTrustStore? trustStore = null)
    {
        var (bundle, expectedDigest, errorMessage) = DeserializeAndVerifyWithMessage(payload, trustStore);
        return errorMessage is null ? (bundle, expectedDigest, null) : (null, null, Results.BadRequest(errorMessage));
    }

    internal static (SoftwareSkillPackage? Bundle, string? ExpectedDigest, string? ErrorMessage) DeserializeAndVerifyWithMessage(
        byte[] payload,
        ISkillSignerTrustStore? trustStore = null)
    {
        SoftwareSkillPackage? bundle;
        try { bundle = JsonSerializer.Deserialize(payload, MarketplaceContractsJson.Default.SoftwareSkillPackage); }
        catch (JsonException) { return (null, null, "Malformed SkillBundle JSON."); }

        if (bundle?.Manifest is null) { return (null, null, "SkillBundle or Manifest is missing."); }
        var expectedDigest = SoftwareSkillPackage.ComputeDigest(
            bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs,
            bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        if (string.IsNullOrWhiteSpace(bundle.Sha256)
            || !string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            return (null, null, "SkillBundle content digest verification failed.");
        }

        var effectiveTrustStore = trustStore ?? InMemorySkillSignerTrustStore.Empty;
        if (!SkillBundleSigning.VerifyBundleSignature(bundle, effectiveTrustStore, out var sigError))
        {
            return (null, null, sigError ?? "SkillBundle Ed25519 signature verification failed.");
        }

        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, compiledPeBlobs: null, requireSigned: true, requireFeatureFiles: false, trustStore: effectiveTrustStore);
        return scan.Passed ? (bundle, expectedDigest, null) : (null, null, $"SkillBundle failed safety scan: {string.Join("; ", scan.Findings)}");
    }
}
