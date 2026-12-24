using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.Modules.Apps;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.Mesh.Neurons;

internal static partial class MeshSkillBundleVerifier
{
    private const int PublicKeyBytes = 32;
    private const int SignatureBytes = 64;
    private static readonly string[] PrivateMarkers = ["User: ", "Reply: ", "Assistant: ", "[Transcript]", "conversations/"];
    private static readonly string[] BannedScriptApis =
    [
        "System.IO.File", "System.IO.Directory", "System.IO.FileStream", "System.Diagnostics.Process",
        "System.Net.Http", "System.Net.Sockets", "System.Reflection.Emit", "System.Runtime.InteropServices.Marshal",
        "DllImport", "LibraryImport", "Assembly.Load", "Environment.GetEnvironmentVariable", "IGrainFactory", "SiloNeurons", "unsafe ",
    ];

    public static void VerifyDownloadedBundleBytes(byte[] rawBytes, string? expectedCasSha256, string expectedBundleSha256)
    {
        if (rawBytes.LongLength == 0 || rawBytes.LongLength > SoftwareSkillPackage.MaxBundleBytes)
        {
            throw new InvalidDataException($"Skill bundle payload length {rawBytes.LongLength} violates (0, 20 MiB].");
        }

        if (!string.IsNullOrWhiteSpace(expectedCasSha256))
        {
            var wireSha = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
            if (!string.Equals(wireSha, expectedCasSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Skill CAS wire SHA-256 mismatch: expected '{expectedCasSha256}', got '{wireSha}'.");
            }
        }

        var bundle = JsonSerializer.Deserialize(rawBytes, MarketplaceContractsJson.Default.SoftwareSkillPackage)
            ?? throw new InvalidDataException("Shared skill bundle JSON deserialized to null.");
        if (bundle.Manifest is null) { throw new InvalidDataException("Shared skill bundle manifest is missing."); }

        VerifyDigest(bundle, expectedBundleSha256);
        VerifyEd25519Signatures(bundle);
        ScanBundleSafety(bundle);
    }

    private static void VerifyDigest(SoftwareSkillPackage bundle, string expectedBundleSha256)
    {
        var computed = SoftwareSkillPackage.ComputeDigest(
            bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs, bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        var expected = expectedBundleSha256.Trim();
        if (!string.Equals(computed, expected, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Sha256, expected, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Skill bundle digest mismatch: expected '{expectedBundleSha256}', computed '{computed}'.");
        }
    }

    private static void VerifyEd25519Signatures(SoftwareSkillPackage bundle)
    {
        var cert = bundle.EvalCertificate;
        if (cert is null || !string.Equals(cert.BundleSha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' missing or mismatched EvalCertificate.");
        }

        if (string.IsNullOrWhiteSpace(cert.SignerPublicKey) || cert.SignerPublicKey.Length != PublicKeyBytes * 2 || !cert.SignerPublicKey.All(Uri.IsHexDigit))
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' has invalid Ed25519 signer public key.");
        }

        var (pubBytes, certSig, bundleSig) = DecodeSignatureBytes(bundle, cert);
        var pub = new Ed25519PublicKeyParameters(pubBytes, 0);
        if (!VerifyBytes(pub, BuildCertificatePayload(cert), certSig))
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' EvalCertificate Ed25519 verification failed.");
        }

        if (!VerifyBytes(pub, BuildBundlePayload(bundle.Sha256, cert.SignatureBase64 ?? string.Empty), bundleSig))
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' PublisherSignatureBase64 verification failed.");
        }
    }

    private static (byte[] Pub, byte[] CertSig, byte[] BundleSig) DecodeSignatureBytes(SoftwareSkillPackage bundle, EvalCertificate cert)
    {
        try
        {
            var pub = Convert.FromHexString(cert.SignerPublicKey!);
            var certSig = Convert.FromBase64String(cert.SignatureBase64 ?? string.Empty);
            var bundleSig = Convert.FromBase64String(bundle.PublisherSignatureBase64 ?? string.Empty);
            if (certSig.Length != SignatureBytes || bundleSig.Length != SignatureBytes)
            {
                throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' carries malformed 64-byte Ed25519 signature.");
            }

            return (pub, certSig, bundleSig);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' malformed Ed25519 encoding: {ex.Message}", ex);
        }
    }

    private static byte[] BuildCertificatePayload(EvalCertificate cert) => Encoding.UTF8.GetBytes(string.Create(
        CultureInfo.InvariantCulture,
        $"intochat-skill-cert-v1\nsha256={cert.BundleSha256.ToLowerInvariant()}\nepoch={cert.Epoch}\npass={cert.HeldOutPassAt1:R}\nbase={cert.BaselinePassAt1:R}\noffload={cert.OffloadRatio:R}\nece={cert.ExpectedCalibrationError:R}\nfoils={cert.FoilFalsePositives}\nbdd_pass={cert.BddPassedCount}\nbdd_total={cert.BddTotalCount}\nissued={cert.IssuedAt.UtcTicks}\n"));

    private static byte[] BuildBundlePayload(string bundleSha256, string certSignatureBase64)
        => Encoding.UTF8.GetBytes($"intochat-skill-bundle-v1|{bundleSha256.ToLowerInvariant()}|{certSignatureBase64}");

    private static bool VerifyBytes(Ed25519PublicKeyParameters publicKey, byte[] payload, byte[] signature)
    {
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, publicKey);
        verifier.BlockUpdate(payload, 0, payload.Length);
        return verifier.VerifySignature(signature);
    }

    private static void ScanBundleSafety(SoftwareSkillPackage bundle)
    {
        var findings = new List<string>();
        if (string.IsNullOrWhiteSpace(bundle.Manifest.SkillId) || !bundle.Manifest.SkillId.Contains('/', StringComparison.Ordinal))
        {
            findings.Add("SkillId must use canonical 'publisher/slug' format.");
        }

        ScanText("manifest.title", bundle.Manifest.Title, findings);
        ScanText("manifest.summary", bundle.Manifest.Summary, findings);
        ScanExpertiseAndRules(bundle, findings);
        ScanScriptsAndFeatures(bundle, findings);
        if (findings.Count > 0)
        {
            throw new InvalidOperationException($"Shared skill '{bundle.Manifest.SkillId}' failed privacy/safety verification: {string.Join("; ", findings)}");
        }
    }

    private static void ScanExpertiseAndRules(SoftwareSkillPackage bundle, List<string> findings)
    {
        if (bundle.Expertise is { } exp)
        {
            ScanText("expertise.sourceTag", exp.SourceTag, findings);
            foreach (var z in exp.Zettels ?? []) { ScanText($"zettel:{z.KnotId}", z.Summary, findings); ScanText($"zettel:{z.KnotId}:anchor", z.EnvironmentAnchor, findings); }
            foreach (var r in exp.Rules ?? []) { ScanText($"rule:{r.RuleId}", r.CSharpExpressionSource, findings); }
        }

        foreach (var ownerRule in bundle.OwnerRules ?? [])
        {
            ScanText($"ownerRule:{ownerRule.Subject}:subject", ownerRule.Subject, findings);
            ScanText($"ownerRule:{ownerRule.Subject}:text", ownerRule.RuleText, findings);
        }
    }

    private static void ScanScriptsAndFeatures(SoftwareSkillPackage bundle, List<string> findings)
    {
        foreach (var script in bundle.Scripts ?? [])
        {
            var src = script.Source ?? string.Empty;
            ScanText($"script:{script.ScriptId}", src, findings);
            foreach (var banned in BannedScriptApis)
            {
                if (src.Contains(banned, StringComparison.Ordinal)) { findings.Add($"script:{script.ScriptId}: forbidden API '{banned}'."); }
            }
        }

        foreach (var feature in bundle.FeatureFiles ?? [])
        {
            ScanText($"feature:{feature.Path}", feature.Content, findings);
        }
    }

    private static void ScanText(string label, string? text, List<string> findings)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }
        foreach (var m in PrivateMarkers) { if (text.Contains(m, StringComparison.Ordinal)) { findings.Add($"{label}: leak marker '{m}'."); } }
        if (WinHomeRegex().IsMatch(text) || UnixHomeRegex().IsMatch(text) || FileUriRegex().IsMatch(text)) { findings.Add($"{label}: local path leak."); }
        if (EmailRegex().IsMatch(text)) { findings.Add($"{label}: email leak."); }
        if (SecretRegex().IsMatch(text) || AssignSecretRegex().IsMatch(text)) { findings.Add($"{label}: secret/token leak."); }
    }

    [GeneratedRegex(@"(?i)(?:[A-Za-z]:\\Users\\|\\\\[A-Za-z0-9._-]+\\|C:\\ProgramData\\)", RegexOptions.CultureInvariant)] private static partial Regex WinHomeRegex();
    [GeneratedRegex(@"(?:/home/[A-Za-z0-9._-]+/|/Users/[A-Za-z0-9._-]+/|/root/)", RegexOptions.CultureInvariant)] private static partial Regex UnixHomeRegex();
    [GeneratedRegex(@"(?i)file:///", RegexOptions.CultureInvariant)] private static partial Regex FileUriRegex();
    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)] private static partial Regex EmailRegex();
    [GeneratedRegex(@"(?:sk-[A-Za-z0-9_-]{12,}|ghp_[A-Za-z0-9]{12,}|gho_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{12,}|AIza[0-9A-Za-z_-]{16,}|AKIA[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]+|-----BEGIN [A-Z ]*PRIVATE KEY-----|PIN_VAULT_WRAP|Bearer\s+[A-Za-z0-9._-]{16,})", RegexOptions.CultureInvariant)] private static partial Regex SecretRegex();
    [GeneratedRegex(@"(?i)(?:api[_-]?key|secret[_-]?key|password|access[_-]?token|client[_-]?secret)\s*[:=]\s*['""][^'""]{8,}['""]", RegexOptions.CultureInvariant)] private static partial Regex AssignSecretRegex();
}
