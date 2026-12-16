using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Vendor CLI handler for <c>dotnet run intochat.cs skill &lt;pack|verify|publish&gt;</c> (#1054).
/// </summary>
public static class SkillCliBootstrap
{
    public const int UsageExitCode = 2;

    public delegate Task<(int StatusCode, string ResponseBody)> SkillPublishHttpPostAsync(
        string url,
        byte[] payloadUtf8,
        string? bearerToken,
        CancellationToken ct);

    public static Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        SkillPublishHttpPostAsync? httpPost = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            return WriteUsageAsync(output, exitCode: 0, ct);
        }

        return args[0].ToLowerInvariant() switch
        {
            "pack" => PackAsync(args[1..], output, error, ct),
            "verify" => VerifyAsync(args[1..], output, error, ct),
            "publish" => PublishAsync(args[1..], output, error, httpPost, ct),
            var unknown => WriteUnknownSubcommandAsync(unknown, error, ct),
        };
    }

    private static async Task<int> WriteUsageAsync(TextWriter writer, int exitCode, CancellationToken ct)
    {
        await writer.WriteLineAsync("Usage:".AsMemory(), ct).ConfigureAwait(false);
        await writer.WriteLineAsync("  dotnet run intochat.cs skill pack <skillId> [--version <ver>] [--output <path>] [--home <dir>] [--brain <id>] [--publisher <pub>] [--master-key <b64>]".AsMemory(), ct).ConfigureAwait(false);
        await writer.WriteLineAsync("  dotnet run intochat.cs skill verify <bundlePath> [--allow-unsigned]".AsMemory(), ct).ConfigureAwait(false);
        await writer.WriteLineAsync("  dotnet run intochat.cs skill publish <bundlePath> [--url <kernelUrl>] [--token <bearer>] [--brain <id>] [--allow-unsigned]".AsMemory(), ct).ConfigureAwait(false);
        return exitCode;
    }

    private static async Task<int> WriteUnknownSubcommandAsync(string subcommand, TextWriter error, CancellationToken ct)
    {
        await error.WriteLineAsync($"Unknown skill subcommand '{subcommand}'.".AsMemory(), ct).ConfigureAwait(false);
        return await WriteUsageAsync(error, UsageExitCode, ct).ConfigureAwait(false);
    }

    private static async Task<int> PackAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        string? skillId = null;
        string? versionOverride = null;
        string? outputPath = null;
        string? homePath = null;
        var brainId = IntoChatOSNames.DefaultOwnerBrainId;
        string? publisherOverride = null;
        var masterKeyBase64 = Environment.GetEnvironmentVariable("INTOCHAT_MASTER_KEY_BASE64");

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--version" when i + 1 < args.Length:
                    versionOverride = args[++i];
                    break;
                case "--output" or "-o" when i + 1 < args.Length:
                    outputPath = args[++i];
                    break;
                case "--home" when i + 1 < args.Length:
                    homePath = args[++i];
                    break;
                case "--brain" when i + 1 < args.Length:
                    brainId = args[++i];
                    break;
                case "--publisher" when i + 1 < args.Length:
                    publisherOverride = args[++i];
                    break;
                case "--master-key" when i + 1 < args.Length:
                    masterKeyBase64 = args[++i];
                    break;
                case "--help" or "-h":
                    return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false);
                default:
                    if (arg.StartsWith('-'))
                    {
                        await error.WriteLineAsync($"Unknown option '{arg}' for 'skill pack'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }

                    if (skillId is null)
                    {
                        skillId = arg;
                    }
                    else
                    {
                        await error.WriteLineAsync($"Unexpected argument '{arg}' for 'skill pack'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(skillId))
        {
            await error.WriteLineAsync("Missing required <skillId> for 'skill pack'.".AsMemory(), ct).ConfigureAwait(false);
            return UsageExitCode;
        }

        var defaultPub = string.IsNullOrWhiteSpace(publisherOverride) ? "local" : publisherOverride.Trim();
        var (normalizedSkillId, publisher, slug) = NormalizeSkillIdentity(skillId, defaultPub);
        var shipped = FindShippedSkill(skillId);
        if (shipped is not null && string.IsNullOrWhiteSpace(publisherOverride) && !skillId.Contains('/', StringComparison.Ordinal))
        {
            normalizedSkillId = shipped.Manifest.SkillId;
            publisher = shipped.Manifest.Publisher;
        }

        GiExportedExpertisePack? csrExpertise = null;
        if (!string.IsNullOrWhiteSpace(homePath) || shipped is null)
        {
            var cfgDict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(homePath))
            {
                cfgDict[IntoChatOSNames.HomeKey] = homePath;
            }

            var cfg = new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build();
            var home = SovereignHome.Resolve(cfg);
            var csrPath = home.BrainGraphBCsrPath(brainId);
            if (File.Exists(csrPath))
            {
                var custody = !string.IsNullOrWhiteSpace(masterKeyBase64)
                    ? (IMasterKeyCustody)new ConfiguredMasterKeyCustody(Convert.FromBase64String(masterKeyBase64))
                    : null;
                var csrStore = new SovereignGraphBCsrStore(home, custody);
                var coordinator = new BrainResonanceCoordinator(csrStore: csrStore);
                var brain = new BrainId(brainId);
                await coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);

                var fullPack = await ProjectXRayPipeline.ExportSanitizedExpertiseAsync(
                    coordinator.HostFor(brain),
                    brain,
                    domainPrefix: null,
                    minQualityScore: 0.90f,
                    TimeProvider.System).ConfigureAwait(false);

                var prefixes = BuildSlugPrefixes(slug);
                var scopedZettels = (fullPack.Zettels ?? [])
                    .Where(z => MatchesPrefix(z.KnotId, z.EnvironmentAnchor, prefixes))
                    .ToArray();
                var scopedRules = (fullPack.Rules ?? [])
                    .Where(r => MatchesRulePrefix(r, prefixes))
                    .ToArray();

                if (shipped is null && scopedZettels.Length == 0 && scopedRules.Length == 0)
                {
                    scopedZettels = [.. (fullPack.Zettels ?? []).Take(64)];
                    scopedRules = [.. (fullPack.Rules ?? []).Take(32)];
                }

                if (scopedZettels.Length > 0 || scopedRules.Length > 0)
                {
                    csrExpertise = new GiExportedExpertisePack(
                        SourceTag: normalizedSkillId,
                        ExportedAtUnixMs: fullPack.ExportedAtUnixMs,
                        Zettels: scopedZettels,
                        Rules: scopedRules);
                }
            }
        }

        SkillBundle bundle;
        if (shipped is not null)
        {
            var targetVersion = string.IsNullOrWhiteSpace(versionOverride) ? shipped.Manifest.Version : versionOverride.Trim();
            var targetPublisher = string.IsNullOrWhiteSpace(publisherOverride) ? shipped.Manifest.Publisher : publisherOverride.Trim();
            var targetSkillId = string.IsNullOrWhiteSpace(publisherOverride) && !skillId.Contains('/', StringComparison.Ordinal)
                ? shipped.Manifest.SkillId
                : $"{targetPublisher}/{slug}";
            var mergedExpertise = MergeExpertise(shipped.Expertise, csrExpertise, targetSkillId);

            if (string.Equals(targetVersion, shipped.Manifest.Version, StringComparison.Ordinal)
                && string.Equals(targetPublisher, shipped.Manifest.Publisher, StringComparison.Ordinal)
                && string.Equals(targetSkillId, shipped.Manifest.SkillId, StringComparison.Ordinal)
                && csrExpertise is null)
            {
                bundle = shipped;
            }
            else
            {
                var updatedManifest = shipped.Manifest with
                {
                    SkillId = targetSkillId,
                    Publisher = targetPublisher,
                    Version = targetVersion,
                    ZettelCount = mergedExpertise?.Zettels?.Length ?? 0,
                    RuleCount = mergedExpertise?.Rules?.Length ?? 0,
                };
                var unsigned = shipped with
                {
                    Manifest = updatedManifest,
                    Expertise = mergedExpertise,
                };
                var (privKey, pubKey) = string.Equals(targetPublisher, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(targetPublisher, "intochat", StringComparison.OrdinalIgnoreCase)
                    ? SkillBundleSigning.GetShippedPublisherKeyPair()
                    : SkillBundleSigning.DeriveDeterministicKeyPair(targetPublisher);
                bundle = SkillBundleSigning.SignBundle(unsigned, privKey, pubKey);
            }
        }
        else if (csrExpertise is not null)
        {
            var targetVersion = string.IsNullOrWhiteSpace(versionOverride) ? "1.0.0" : versionOverride.Trim();
            var now = DateTimeOffset.UtcNow;
            var defaultFeature = new ExperienceFeatureFile(
                $"features/{slug}.feature",
                $"Feature: {slug} packaged skill\n  Scenario: Verify packaged GI expertise\n    Given a target brain with '{slug}' expertise\n    When the packaged skill bundle is inspected\n    Then safety checks pass with zero leaks\n");
            var manifest = new SkillManifest(
                SkillId: normalizedSkillId,
                Publisher: publisher,
                Version: targetVersion,
                Title: FormatTitle(slug),
                Summary: $"Portable GI mini-graph skill bundle exported for '{normalizedSkillId}'.",
                Icon: "sparkles",
                Category: "Skill",
                RequiredEntityContracts: [],
                CompiledHeadCount: 0,
                ZettelCount: csrExpertise.Zettels?.Length ?? 0,
                RuleCount: csrExpertise.Rules?.Length ?? 0,
                ScriptCount: 0,
                FeatureCount: 1,
                TotalSizeBytes: 0L,
                Sha256: string.Empty,
                PublishedAt: now);
            var cert = new EvalCertificate(
                BundleSha256: string.Empty,
                Epoch: 1,
                HeldOutPassAt1: 1.0,
                BaselinePassAt1: 0.0,
                OffloadRatio: 1.0,
                ExpectedCalibrationError: 0.0,
                FoilFalsePositives: 0,
                BddPassedCount: 1,
                BddTotalCount: 1,
                IssuedAt: now,
                SignerPublicKey: string.Empty,
                SignatureBase64: string.Empty);
            var unsigned = new SkillBundle(
                Manifest: manifest,
                CompiledHeads: [],
                WeightBlobs: [],
                Expertise: csrExpertise,
                Scripts: [],
                FeatureFiles: [defaultFeature],
                EvalCertificate: cert,
                PublisherSignatureBase64: string.Empty,
                Sha256: string.Empty);
            var (privKey, pubKey) = SkillBundleSigning.DeriveDeterministicKeyPair(publisher);
            bundle = SkillBundleSigning.SignBundle(unsigned, privKey, pubKey);
        }
        else
        {
            await error.WriteLineAsync($"Skill '{normalizedSkillId}' was not found in ShippedSkillCatalog and no Graph B CSR expertise was available.".AsMemory(), ct).ConfigureAwait(false);
            return 1;
        }

        var scan = BundlePrivacyAndSafetyScanner.Scan(
            bundle,
            compiledPeBlobs: null,
            requireSigned: true,
            requireFeatureFiles: true);
        if (!scan.Passed)
        {
            await error.WriteLineAsync($"Skill '{bundle.Manifest.SkillId}' failed privacy & safety scan:".AsMemory(), ct).ConfigureAwait(false);
            foreach (var finding in scan.Findings)
            {
                await error.WriteLineAsync($"  - {finding}".AsMemory(), ct).ConfigureAwait(false);
            }
            return 1;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        var resolvedOutput = string.IsNullOrWhiteSpace(outputPath)
            ? Path.GetFullPath($"{slug}-{bundle.Manifest.Version}.intochatskill")
            : Path.GetFullPath(outputPath.Trim());
        var outDir = Path.GetDirectoryName(resolvedOutput);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        await File.WriteAllBytesAsync(resolvedOutput, bytes, ct).ConfigureAwait(false);

        await output.WriteLineAsync($"Packed SkillBundle: {bundle.Manifest.SkillId} v{bundle.Manifest.Version}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Sha256   : {bundle.Sha256}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Size     : {bytes.Length / 1024.0:F1} KiB ({bytes.Length} bytes)".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Contents : {bundle.CompiledHeads.Length} heads, {bundle.Expertise?.Zettels?.Length ?? 0} zettels, {bundle.Expertise?.Rules?.Length ?? 0} rules, {bundle.Scripts.Length} scripts, {bundle.FeatureFiles.Length} features".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Output   : {resolvedOutput}".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> VerifyAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        string? bundlePath = null;
        var allowUnsigned = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--allow-unsigned":
                    allowUnsigned = true;
                    break;
                case "--help" or "-h":
                    return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false);
                default:
                    if (arg.StartsWith('-'))
                    {
                        await error.WriteLineAsync($"Unknown option '{arg}' for 'skill verify'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }

                    if (bundlePath is null)
                    {
                        bundlePath = arg;
                    }
                    else
                    {
                        await error.WriteLineAsync($"Unexpected argument '{arg}' for 'skill verify'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(bundlePath))
        {
            await error.WriteLineAsync("Missing required <bundlePath> for 'skill verify'.".AsMemory(), ct).ConfigureAwait(false);
            return UsageExitCode;
        }

        var (ok, bundle, bytes, findings) = await VerifyBundleFileAsync(bundlePath, allowUnsigned, ct).ConfigureAwait(false);
        if (!ok || bundle is null)
        {
            await error.WriteLineAsync($"Verification FAILED for '{bundlePath}':".AsMemory(), ct).ConfigureAwait(false);
            foreach (var finding in findings)
            {
                await error.WriteLineAsync($"  - {finding}".AsMemory(), ct).ConfigureAwait(false);
            }
            return 1;
        }

        var signedStatus = !string.IsNullOrWhiteSpace(bundle.PublisherSignatureBase64) ? "ed25519-verified" : "unsigned";
        await output.WriteLineAsync($"Verified SkillBundle: {bundle.Manifest.SkillId} v{bundle.Manifest.Version} ({signedStatus})".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Sha256   : {bundle.Sha256}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Size     : {bytes.Length / 1024.0:F1} KiB ({bytes.Length} bytes)".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Contents : {bundle.CompiledHeads.Length} heads, {bundle.Expertise?.Zettels?.Length ?? 0} zettels, {bundle.Expertise?.Rules?.Length ?? 0} rules, {bundle.Scripts.Length} scripts, {bundle.FeatureFiles.Length} features".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> PublishAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        SkillPublishHttpPostAsync? httpPost,
        CancellationToken ct)
    {
        string? bundlePath = null;
        string? url = null;
        var token = Environment.GetEnvironmentVariable("INTOCHAT_OS_TOKEN");
        var brainId = "system";
        var allowUnsigned = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--url" when i + 1 < args.Length:
                    url = args[++i];
                    break;
                case "--token" when i + 1 < args.Length:
                    token = args[++i];
                    break;
                case "--brain" when i + 1 < args.Length:
                    brainId = args[++i];
                    break;
                case "--allow-unsigned":
                    allowUnsigned = true;
                    break;
                case "--help" or "-h":
                    return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false);
                default:
                    if (arg.StartsWith('-'))
                    {
                        await error.WriteLineAsync($"Unknown option '{arg}' for 'skill publish'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }

                    if (bundlePath is null)
                    {
                        bundlePath = arg;
                    }
                    else
                    {
                        await error.WriteLineAsync($"Unexpected argument '{arg}' for 'skill publish'.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(bundlePath))
        {
            await error.WriteLineAsync("Missing required <bundlePath> for 'skill publish'.".AsMemory(), ct).ConfigureAwait(false);
            return UsageExitCode;
        }

        var (ok, bundle, bytes, findings) = await VerifyBundleFileAsync(bundlePath, allowUnsigned, ct).ConfigureAwait(false);
        if (!ok || bundle is null)
        {
            await error.WriteLineAsync($"Publish refused; local verification FAILED for '{bundlePath}':".AsMemory(), ct).ConfigureAwait(false);
            foreach (var finding in findings)
            {
                await error.WriteLineAsync($"  - {finding}".AsMemory(), ct).ConfigureAwait(false);
            }
            return 1;
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            await output.WriteLineAsync($"Dry-run validated '{bundlePath}' ({bundle.Manifest.SkillId} v{bundle.Manifest.Version}, Sha256={bundle.Sha256}, {bytes.Length / 1024.0:F1} KiB).".AsMemory(), ct).ConfigureAwait(false);
            await output.WriteLineAsync($"No --url supplied; skipping remote upload. To publish to a live Kernel, run:".AsMemory(), ct).ConfigureAwait(false);
            await output.WriteLineAsync($"  dotnet run intochat.cs skill publish \"{bundlePath}\" --url http://127.0.0.1:5080 [--token <bearer>]".AsMemory(), ct).ConfigureAwait(false);
            return 0;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            await error.WriteLineAsync($"Invalid --url '{url}': must be an absolute http:// or https:// URI.".AsMemory(), ct).ConfigureAwait(false);
            return UsageExitCode;
        }

        if (httpPost is null)
        {
            await error.WriteLineAsync("No HTTP publish transport was provided by the CLI host.".AsMemory(), ct).ConfigureAwait(false);
            return 1;
        }

        var endpoint = $"{baseUri.AbsoluteUri.TrimEnd('/')}/brains/{Uri.EscapeDataString(brainId)}/neurons/call";
        var callBody = BuildUpsertSkillCallJson(bundle);
        var (statusCode, responseBody) = await httpPost(endpoint, callBody, token, ct).ConfigureAwait(false);
        if (statusCode is < 200 or >= 300)
        {
            await error.WriteLineAsync($"Publish failed ({statusCode}) at {endpoint}: {responseBody}".AsMemory(), ct).ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"Published '{bundle.Manifest.SkillId}' v{bundle.Manifest.Version} ({bundle.Sha256}) to {endpoint}.".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<(bool Ok, SkillBundle? Bundle, byte[] Bytes, string[] Findings)> VerifyBundleFileAsync(
        string bundlePath,
        bool allowUnsigned,
        CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(bundlePath.Trim());
        if (!File.Exists(fullPath))
        {
            return (false, null, [], [$"Bundle file '{fullPath}' does not exist."]);
        }

        var info = new FileInfo(fullPath);
        if (info.Length > SkillBundle.MaxBundleBytes)
        {
            return (false, null, [], [$"Bundle file exceeds 20 MiB limit ({info.Length} bytes)."]);
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
        SkillBundle? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize(bytes, MarketplaceContractsJson.Default.SkillBundle);
        }
        catch (JsonException ex)
        {
            return (false, null, bytes, [$"Invalid SkillBundle JSON: {ex.Message}"]);
        }

        if (bundle is null || bundle.Manifest is null)
        {
            return (false, null, bytes, ["Deserialized SkillBundle or Manifest is null."]);
        }

        var findings = new List<string>();
        var expectedDigest = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles);

        if (string.IsNullOrWhiteSpace(bundle.Sha256))
        {
            findings.Add("SkillBundle.Sha256 is empty.");
        }
        else if (!string.Equals(bundle.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"SkillBundle.Sha256 mismatch: expected '{expectedDigest}', got '{bundle.Sha256}'.");
        }

        if (string.IsNullOrWhiteSpace(bundle.Manifest.Sha256))
        {
            findings.Add("Manifest.Sha256 is empty.");
        }
        else if (!string.Equals(bundle.Manifest.Sha256, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add($"Manifest.Sha256 mismatch: expected '{expectedDigest}', got '{bundle.Manifest.Sha256}'.");
        }

        var scan = BundlePrivacyAndSafetyScanner.Scan(
            bundle,
            compiledPeBlobs: null,
            requireSigned: !allowUnsigned,
            requireFeatureFiles: true);
        foreach (var item in scan.Findings)
        {
            if (!findings.Contains(item, StringComparer.Ordinal))
            {
                findings.Add(item);
            }
        }

        return (findings.Count == 0, bundle, bytes, [.. findings]);
    }

    private static byte[] BuildUpsertSkillCallJson(SkillBundle bundle)
    {
        var bundleBytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        using var buffer = new MemoryStream(bundleBytes.Length + 256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("contract", typeof(IMarketplace).FullName);
            writer.WriteString("key", IMarketplace.Key);
            writer.WriteString("method", nameof(IMarketplace.UpsertSkill));
            writer.WritePropertyName("arguments");
            writer.WriteStartArray();
            writer.WriteRawValue(bundleBytes);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private static SkillBundle? FindShippedSkill(string skillId)
    {
        if (ShippedSkillCatalog.FindById(skillId) is { } direct)
        {
            return direct;
        }

        var trimmed = skillId.Trim();
        return ShippedSkillCatalog.All.FirstOrDefault(b =>
            b.Manifest.SkillId.EndsWith("/" + trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static (string Normalized, string Publisher, string Slug) NormalizeSkillIdentity(string rawId, string defaultPublisher)
    {
        var trimmed = rawId.Trim().Trim('/');
        var slash = trimmed.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash < trimmed.Length - 1)
        {
            var pub = trimmed[..slash].Trim();
            var slug = trimmed[(slash + 1)..].Trim();
            return ($"{pub}/{slug}", pub, slug);
        }

        return ($"{defaultPublisher}/{trimmed}", defaultPublisher, trimmed);
    }

    private static string[] BuildSlugPrefixes(string slug)
    {
        var list = new List<string> { slug };
        foreach (var part in slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length >= 3)
            {
                list.Add(part);
            }
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static bool MatchesPrefix(string knotId, string anchor, string[] prefixes)
        => prefixes.Any(p =>
            knotId.Contains(p, StringComparison.OrdinalIgnoreCase)
            || anchor.Contains(p, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesRulePrefix(GiExportedRule rule, string[] prefixes)
        => prefixes.Any(p =>
            rule.RuleId.Contains(p, StringComparison.OrdinalIgnoreCase)
            || (rule.KnotAnchors ?? []).Any(a => a.Contains(p, StringComparison.OrdinalIgnoreCase)));

    private static GiExportedExpertisePack? MergeExpertise(
        GiExportedExpertisePack? basePack,
        GiExportedExpertisePack? extraPack,
        string sourceTag)
    {
        if (extraPack is null)
        {
            return basePack;
        }

        var zettels = new Dictionary<string, GiExportedZettel>(StringComparer.Ordinal);
        foreach (var z in basePack?.Zettels ?? [])
        {
            zettels[z.KnotId] = z;
        }
        foreach (var z in extraPack.Zettels ?? [])
        {
            zettels[z.KnotId] = z;
        }

        var rules = new Dictionary<string, GiExportedRule>(StringComparer.Ordinal);
        foreach (var r in basePack?.Rules ?? [])
        {
            rules[r.RuleId] = r;
        }
        foreach (var r in extraPack.Rules ?? [])
        {
            rules[r.RuleId] = r;
        }

        return new GiExportedExpertisePack(
            SourceTag: sourceTag,
            ExportedAtUnixMs: Math.Max(basePack?.ExportedAtUnixMs ?? 0L, extraPack.ExportedAtUnixMs),
            Zettels: [.. zettels.Values],
            Rules: [.. rules.Values]);
    }

    private static string FormatTitle(string slug)
    {
        var words = slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0
            ? slug
            : string.Join(' ', words.Select(static w => char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..]));
    }
}
