using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Zero-trust privacy, PII/secret, local-path, <c>[EntityContract]</c> preference, PE metadata,
/// BDD structure, and 20 MiB cap scanner for portable <see cref="SkillBundle"/> packages (#1048).
/// Any finding causes <see cref="SkillSafetyScanReport.Passed"/> to be <see langword="false"/>.
/// </summary>
internal static partial class BundlePrivacyAndSafetyScanner
{
    private static readonly string[] PrivateTranscriptMarkers =
    [
        "User: ",
        "Reply: ",
        "Assistant: ",
        "[Transcript]",
        "conversations/",
    ];

    private static readonly string[] BannedScriptApis =
    [
        "System.IO.File",
        "System.IO.Directory",
        "System.IO.FileStream",
        "System.Diagnostics.Process",
        "System.Net.Http",
        "System.Net.Sockets",
        "System.Reflection.Emit",
        "System.Runtime.InteropServices.Marshal",
        "DllImport",
        "LibraryImport",
        "Assembly.Load",
        "Environment.GetEnvironmentVariable",
        "IGrainFactory",
        "SiloNeurons",
        "unsafe ",
    ];

    private static readonly (string ConcreteSymbol, string PreferredContract)[] ConcreteAdapterPreferences =
    [
        ("IArtCraftStudio", "IRasterCanvasEntity (entity.canvas.raster)"),
        ("IGitHubRepo", "ISourceControlEntity (entity.vcs)"),
        ("IWebSearch", "IDocumentationEntity (entity.docs.official)"),
        ("IMcpToolConnection", "an [EntityContract] facade (IDocumentationEntity / ISourceControlEntity / IRasterCanvasEntity)"),
    ];

    public static SkillSafetyScanReport Scan(
        SkillBundle bundle,
        IReadOnlyList<byte[]>? compiledPeBlobs = null,
        bool requireSigned = false,
        bool requireFeatureFiles = true)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var findings = new List<string>();

        if (bundle.Manifest is null)
        {
            findings.Add("SkillBundle manifest is missing.");
            return new SkillSafetyScanReport(false, [.. findings], 0L, bundle.Sha256 ?? string.Empty);
        }

        if (string.IsNullOrWhiteSpace(bundle.Manifest.SkillId)
            || !bundle.Manifest.SkillId.Contains('/', StringComparison.Ordinal))
        {
            findings.Add("SkillId must use canonical 'publisher/slug' format.");
        }

        // 1. Enforce <= 20 MiB size cap
        var serialized = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        long inspectedBytes = serialized.LongLength;
        if (serialized.LongLength > SkillBundle.MaxBundleBytes)
        {
            findings.Add($"SkillBundle exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit ({serialized.LongLength} bytes).");
        }

        if (bundle.Manifest.TotalSizeBytes > SkillBundle.MaxBundleBytes)
        {
            findings.Add($"Manifest TotalSizeBytes exceeds 20 MiB ({bundle.Manifest.TotalSizeBytes} bytes).");
        }

        // 2. Verify content SHA-256 digest & weight blobs
        var expectedDigest = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles,
            bundle.OwnerRules);

        if (!string.IsNullOrWhiteSpace(bundle.Sha256)
            && !string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"SkillBundle SHA-256 mismatch: expected '{expectedDigest}', got '{bundle.Sha256}'.");
        }

        if (!string.IsNullOrWhiteSpace(bundle.Manifest.Sha256)
            && !string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"Manifest SHA-256 mismatch: expected '{expectedDigest}', got '{bundle.Manifest.Sha256}'.");
        }

        var blobBySha = new Dictionary<string, SkillWeightBlob>(StringComparer.OrdinalIgnoreCase);
        long totalDecodedWeightBytes = 0;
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
                totalDecodedWeightBytes += raw.LongLength;
                var actualBlobSha = Convert.ToHexStringLower(SHA256.HashData(raw));
                if (!string.Equals(actualBlobSha, blob.CasSha256, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add($"Weight blob '{blob.CasSha256}' failed SHA-256 integrity verification (actual '{actualBlobSha}').");
                }

                blobBySha[blob.CasSha256] = blob;
            }
            catch (FormatException ex)
            {
                findings.Add($"Weight blob '{blob.CasSha256}' has invalid Base64 payload: {ex.Message}");
            }
        }

        if (totalDecodedWeightBytes > SkillBundle.MaxBundleBytes)
        {
            findings.Add($"Decoded weight blobs exceed 20 MiB ({totalDecodedWeightBytes} bytes).");
        }

        foreach (var headRef in bundle.CompiledHeads ?? [])
        {
            if (string.IsNullOrWhiteSpace(headRef.WeightsCasSha256)
                || !blobBySha.TryGetValue(headRef.WeightsCasSha256, out var matchingBlob))
            {
                findings.Add($"CompiledHead '{headRef.HeadId}' references missing weight blob '{headRef.WeightsCasSha256}'.");
                continue;
            }

            try
            {
                var decoded = SkillWeightSerializer.Deserialize(headRef, matchingBlob);
                if (decoded.Actions.Length == 0)
                {
                    findings.Add($"CompiledHead '{headRef.HeadId}' declares no actions.");
                }
            }
            catch (InvalidDataException ex)
            {
                findings.Add($"CompiledHead '{headRef.HeadId}' failed binary deserialization: {ex.Message}");
            }
        }

        // 3. Signature verification when signed or required
        var hasSignature = !string.IsNullOrWhiteSpace(bundle.PublisherSignatureBase64)
            || !string.IsNullOrWhiteSpace(bundle.EvalCertificate?.SignatureBase64);
        if (requireSigned || hasSignature)
        {
            if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
            {
                findings.Add(sigError ?? "SkillBundle Ed25519 signature verification failed.");
            }
        }

        // 4. Privacy / PII / local home path / transcript / token scan
        ScanText("manifest.title", bundle.Manifest.Title, findings);
        ScanText("manifest.summary", bundle.Manifest.Summary, findings);

        if (bundle.Expertise is { } expertise)
        {
            ScanText("expertise.sourceTag", expertise.SourceTag, findings);
            foreach (var zettel in expertise.Zettels ?? [])
            {
                ScanText($"zettel:{zettel.KnotId}:id", zettel.KnotId, findings);
                ScanText($"zettel:{zettel.KnotId}:summary", zettel.Summary, findings);
                ScanText($"zettel:{zettel.KnotId}:anchor", zettel.EnvironmentAnchor, findings);
                foreach (var tie in zettel.TiedKnotIds ?? [])
                {
                    ScanText($"zettel:{zettel.KnotId}:tie", tie, findings);
                }
            }

            foreach (var rule in expertise.Rules ?? [])
            {
                ScanText($"rule:{rule.RuleId}:id", rule.RuleId, findings);
                ScanText($"rule:{rule.RuleId}:source", rule.CSharpExpressionSource, findings);
                foreach (var binding in rule.ContextBindings ?? [])
                {
                    ScanText($"rule:{rule.RuleId}:binding:{binding.Key}", binding.Value, findings);
                }

                foreach (var anchor in rule.KnotAnchors ?? [])
                {
                    ScanText($"rule:{rule.RuleId}:anchor", anchor, findings);
                }
            }
        }

        foreach (var ownerRule in bundle.OwnerRules ?? [])
        {
            ScanText($"ownerRule:{ownerRule.Subject}:subject", ownerRule.Subject, findings);
            ScanText($"ownerRule:{ownerRule.Subject}:text", ownerRule.RuleText, findings);
        }

        var requiredContracts = bundle.Manifest.RequiredEntityContracts ?? [];
        foreach (var script in bundle.Scripts ?? [])
        {
            var label = $"script:{script.ScriptId}";
            var src = script.Source ?? string.Empty;
            ScanText(label, src, findings);

            foreach (var banned in BannedScriptApis)
            {
                if (src.Contains(banned, StringComparison.Ordinal))
                {
                    findings.Add($"{label}: forbidden host/unsafe API '{banned}' detected.");
                }
            }

            // Enforce [EntityContract] preference when scripts touch docs/vcs/canvas capabilities
            foreach (var (concrete, preferred) in ConcreteAdapterPreferences)
            {
                if (src.Contains(concrete, StringComparison.Ordinal)
                    && !requiredContracts.Any(static c => c.StartsWith("entity.", StringComparison.OrdinalIgnoreCase)))
                {
                    findings.Add($"{label}: uses concrete adapter '{concrete}'; prefer universal [EntityContract] {preferred}.");
                }
            }
        }

        // 5. BDD .feature structural validation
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

            if (!FeatureHeaderRegex().IsMatch(content) || !ScenarioHeaderRegex().IsMatch(content))
            {
                findings.Add($"Feature file '{path}' must declare both 'Feature:' and at least one 'Scenario:'.");
            }
        }

        // 6. PeMetadataSafetyVerifier on any compiled PE assemblies
        if (compiledPeBlobs is not null)
        {
            for (var i = 0; i < compiledPeBlobs.Count; i++)
            {
                var pe = compiledPeBlobs[i];
                var peViolations = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(pe);
                foreach (var v in peViolations)
                {
                    findings.Add($"pe[{i}]: {v}");
                }
            }
        }

        var resolvedSha = string.IsNullOrWhiteSpace(bundle.Sha256) ? expectedDigest : bundle.Sha256;
        return new SkillSafetyScanReport(
            Passed: findings.Count == 0,
            Findings: [.. findings],
            InspectedBytes: inspectedBytes,
            BundleSha256: resolvedSha);
    }

    internal static void ScanText(string fieldLabel, string? text, List<string> findings)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (var marker in PrivateTranscriptMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
            {
                findings.Add($"{fieldLabel}: contains private transcript/conversation leak marker '{marker}'.");
            }
        }

        if (WindowsHomePathRegex().IsMatch(text) || UnixHomePathRegex().IsMatch(text) || FileUriRegex().IsMatch(text))
        {
            findings.Add($"{fieldLabel}: contains local filesystem home/absolute path leak.");
        }

        if (EmailRegex().IsMatch(text))
        {
            findings.Add($"{fieldLabel}: contains email address PII leak.");
        }

        if (SecretTokenRegex().IsMatch(text) || AssignmentSecretRegex().IsMatch(text))
        {
            findings.Add($"{fieldLabel}: contains potential secret/API token/private-key leak.");
        }
    }

    [GeneratedRegex(@"(?i)(?:[A-Za-z]:\\Users\\|\\\\[A-Za-z0-9._-]+\\|C:\\ProgramData\\)", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsHomePathRegex();

    [GeneratedRegex(@"(?:/home/[A-Za-z0-9._-]+/|/Users/[A-Za-z0-9._-]+/|/root/)", RegexOptions.CultureInvariant)]
    private static partial Regex UnixHomePathRegex();

    [GeneratedRegex(@"(?i)file:///", RegexOptions.CultureInvariant)]
    private static partial Regex FileUriRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?:sk-[A-Za-z0-9_-]{12,}|ghp_[A-Za-z0-9]{12,}|gho_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{12,}|AIza[0-9A-Za-z_-]{16,}|AKIA[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]+|-----BEGIN [A-Z ]*PRIVATE KEY-----|PIN_VAULT_WRAP|Bearer\s+[A-Za-z0-9._-]{16,})", RegexOptions.CultureInvariant)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(@"(?i)(?:api[_-]?key|secret[_-]?key|password|access[_-]?token|client[_-]?secret)\s*[:=]\s*['""][^'""]{8,}['""]", RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentSecretRegex();

    [GeneratedRegex(@"(?m)^\s*Feature\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*Scenario(?:\s+Outline)?\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex ScenarioHeaderRegex();
}
