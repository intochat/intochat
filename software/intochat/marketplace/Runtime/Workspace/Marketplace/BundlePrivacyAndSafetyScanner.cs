using System.Text.RegularExpressions;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Telemetry;
namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class BundlePrivacyAndSafetyScanner
{
    public static SkillSafetyScanReport Scan(
        SoftwareSkillPackage bundle,
        IReadOnlyList<byte[]>? compiledPeBlobs = null,
        bool requireSigned = false,
        bool requireFeatureFiles = true,
        ISkillSignerTrustStore? trustStore = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        IntoChatTelemetry.MarketplaceSafetyScans.Add(1);
        var findings = new List<string>();
        if (bundle.Manifest is null)
        {
            findings.Add("SkillBundle manifest is missing.");
            return new SkillSafetyScanReport(false, [.. findings], 0L, bundle.Sha256 ?? string.Empty);
        }
        if (string.IsNullOrWhiteSpace(bundle.Manifest.SkillId) || !bundle.Manifest.SkillId.Contains('/', StringComparison.Ordinal))
        {
            findings.Add("SkillId must use canonical 'publisher/slug' format.");
        }
        else
        {
            CheckPublisherNamespaceIsolation(bundle, findings);
        }
        var inspectedBytes = CheckSizeAndDigests(bundle, findings, out var expectedDigest);
        CheckSignature(bundle, requireSigned, trustStore ?? InMemorySkillSignerTrustStore.Empty, findings);
        ScanBundleText(bundle, findings);
        CheckFeaturesAndPe(bundle, compiledPeBlobs, requireFeatureFiles, findings);
        var resolvedSha = string.IsNullOrWhiteSpace(bundle.Sha256) ? expectedDigest : bundle.Sha256;
        return new SkillSafetyScanReport(findings.Count == 0, [.. findings], inspectedBytes, resolvedSha);
    }

    internal static void ScanText(string fieldLabel, string? text, List<string> findings)
        => BundleSafetyRules.ScanText(fieldLabel, text, findings);

    private static void CheckPublisherNamespaceIsolation(SoftwareSkillPackage bundle, List<string> findings)
    {
        var publisher = bundle.Manifest.SkillId.Split('/', 2)[0].Trim();
        if (string.Equals(publisher, "intochat", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var script in bundle.Scripts ?? [])
        {
            if (string.IsNullOrWhiteSpace(script.Source)) { continue; }
            if (Regex.IsMatch(script.Source, @"(?m)^\s*namespace\s+IntoChat(\s|;|\{|\.)"))
            {
                findings.Add($"External publisher '{publisher}' is forbidden from declaring 'namespace IntoChat.*' in script '{script.ScriptId}'.");
            }
        }
    }

    private static long CheckSizeAndDigests(SoftwareSkillPackage bundle, List<string> findings, out string expectedDigest)
    {
        var serialized = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        if (serialized.LongLength > SoftwareSkillPackage.MaxBundleBytes)
        {
            findings.Add($"SkillBundle exceeds the {SoftwareSkillPackage.MaxBundleBytes}-byte (20 MiB) limit ({serialized.LongLength} bytes).");
        }
        if (bundle.Manifest.TotalSizeBytes > SoftwareSkillPackage.MaxBundleBytes)
        {
            findings.Add($"Manifest TotalSizeBytes exceeds 20 MiB ({bundle.Manifest.TotalSizeBytes} bytes).");
        }
        expectedDigest = SoftwareSkillPackage.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs,
            bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        if (!string.IsNullOrWhiteSpace(bundle.Sha256) && !string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"SkillBundle SHA-256 mismatch: expected '{expectedDigest}', got '{bundle.Sha256}'.");
        }
        if (!string.IsNullOrWhiteSpace(bundle.Manifest.Sha256) && !string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"Manifest SHA-256 mismatch: expected '{expectedDigest}', got '{bundle.Manifest.Sha256}'.");
        }
        ValidateWeights(bundle, findings);
        return serialized.LongLength;
    }

    private static void ValidateWeights(SoftwareSkillPackage bundle, List<string> findings)
    {
        var blobBySha = new Dictionary<string, SkillWeightBlob>(StringComparer.OrdinalIgnoreCase);
        long totalDecoded = 0;
        foreach (var blob in bundle.WeightBlobs ?? [])
        {
            if (string.IsNullOrWhiteSpace(blob.CasSha256) || string.IsNullOrWhiteSpace(blob.BlobBase64))
            {
                findings.Add("SkillWeightBlob is missing CasSha256 or BlobBase64.");
                continue;
            }
            try
            {
                var raw = Convert.FromBase64String(blob.BlobBase64);
                totalDecoded += raw.LongLength;
                var actualSha = CanonicalSha256.Hex(raw);
                if (!string.Equals(actualSha, blob.CasSha256, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add($"Weight blob '{blob.CasSha256}' failed SHA-256 integrity verification (actual '{actualSha}').");
                }
                blobBySha[blob.CasSha256] = blob;
            }
            catch (FormatException ex) { findings.Add($"Weight blob '{blob.CasSha256}' has invalid Base64 payload: {ex.Message}"); }
        }
        if (totalDecoded > SoftwareSkillPackage.MaxBundleBytes) { findings.Add($"Decoded weight blobs exceed 20 MiB ({totalDecoded} bytes)."); }
        ValidateHeadRefs(bundle.CompiledHeads ?? [], blobBySha, findings);
    }

    private static void ValidateHeadRefs(CompiledHeadBlobRef[] heads, Dictionary<string, SkillWeightBlob> blobBySha, List<string> findings)
    {
        foreach (var headRef in heads)
        {
            if (string.IsNullOrWhiteSpace(headRef.WeightsCasSha256) || !blobBySha.TryGetValue(headRef.WeightsCasSha256, out _))
            {
                findings.Add($"CompiledHead '{headRef.HeadId}' references missing weight blob '{headRef.WeightsCasSha256}'.");
            }
        }
    }

    private static void CheckSignature(SoftwareSkillPackage bundle, bool requireSigned, ISkillSignerTrustStore trustStore, List<string> findings)
    {
        var hasSig = !string.IsNullOrWhiteSpace(bundle.PublisherSignatureBase64) || !string.IsNullOrWhiteSpace(bundle.EvalCertificate?.SignatureBase64);
        if ((requireSigned || hasSig) && !SkillBundleSigning.VerifyBundleSignature(bundle, trustStore, out var sigError))
        {
            findings.Add(sigError ?? "SkillBundle Ed25519 signature verification failed.");
        }
    }

    private static void ScanBundleText(SoftwareSkillPackage bundle, List<string> findings)
    {
        ScanText("manifest.title", bundle.Manifest.Title, findings);
        ScanText("manifest.summary", bundle.Manifest.Summary, findings);
        if (bundle.Expertise is { } expertise)
        {
            ScanText("expertise.sourceTag", expertise.SourceTag, findings);
            foreach (var z in expertise.Zettels ?? [])
            {
                ScanText($"zettel:{z.KnotId}:id", z.KnotId, findings);
                ScanText($"zettel:{z.KnotId}:summary", z.Summary, findings);
                ScanText($"zettel:{z.KnotId}:anchor", z.EnvironmentAnchor, findings);
                foreach (var tie in z.TiedKnotIds ?? []) { ScanText($"zettel:{z.KnotId}:tie", tie, findings); }
            }
            foreach (var r in expertise.Rules ?? [])
            {
                ScanText($"rule:{r.RuleId}:id", r.RuleId, findings);
                ScanText($"rule:{r.RuleId}:source", r.CSharpExpressionSource, findings);
                foreach (var b in r.ContextBindings ?? []) { ScanText($"rule:{r.RuleId}:binding:{b.Key}", b.Value, findings); }
                foreach (var a in r.KnotAnchors ?? []) { ScanText($"rule:{r.RuleId}:anchor", a, findings); }
            }
        }
        foreach (var ownerRule in bundle.OwnerRules ?? [])
        {
            ScanText($"ownerRule:{ownerRule.Subject}:subject", ownerRule.Subject, findings);
            ScanText($"ownerRule:{ownerRule.Subject}:text", ownerRule.RuleText, findings);
        }
        var contracts = bundle.Manifest.RequiredEntityContracts ?? [];
        foreach (var script in bundle.Scripts ?? []) { BundleSafetyRules.ScanScript(script, contracts, findings); }
    }

    private static void CheckFeaturesAndPe(SoftwareSkillPackage bundle, IReadOnlyList<byte[]>? peBlobs, bool requireFeatureFiles, List<string> findings)
    {
        var features = bundle.FeatureFiles ?? [];
        if (requireFeatureFiles && features.Length == 0)
        {
            findings.Add("SkillBundle must include at least one Gherkin .feature specification.");
        }
        foreach (var feature in features)
        {
            var path = feature.Path ?? string.Empty;
            var content = feature.Content ?? string.Empty;
            ScanText($"feature:{path}", content, findings);
            if (!BundleSafetyRules.HasValidFeatureHeaders(content))
            {
                findings.Add($"Feature file '{path}' must declare both 'Feature:' and at least one 'Scenario:'.");
            }
        }
        if (peBlobs is not null)
        {
            for (var i = 0; i < peBlobs.Count; i++)
            {
                foreach (var v in IntoChat.Sdk.Sandbox.PeSurfaceVerifierPort.VerifyAdmittedSurfaceAndNoPInvoke(peBlobs[i]))
                {
                    findings.Add($"pe[{i}]: {v}");
                }
            }
        }
    }
}
