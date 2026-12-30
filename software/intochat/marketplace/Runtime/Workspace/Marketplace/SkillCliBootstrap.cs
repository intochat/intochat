using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Host.Configuration;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class SkillCliBootstrap
{
    public const int UsageExitCode = 2;

    public static Func<string, SoftwareSkillPackage?>? ShippedSkillResolver { get; set; }

    public delegate Task<(int StatusCode, string ResponseBody)> SkillPublishHttpPostAsync(
        string url, byte[] payloadUtf8, string? bearerToken, CancellationToken ct);

    public static Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, SkillPublishHttpPostAsync? httpPost = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help") { return WriteUsageAsync(output, 0, ct); }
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
        await writer.WriteLineAsync("  dotnet run intochat.cs skill publish <bundlePath> [--url <kernelUrl>] [--token <bearer>] [--allow-unsigned]".AsMemory(), ct).ConfigureAwait(false);
        return exitCode;
    }

    private static async Task<int> WriteUnknownSubcommandAsync(string subcommand, TextWriter error, CancellationToken ct)
    {
        await error.WriteLineAsync($"Unknown skill subcommand '{subcommand}'.".AsMemory(), ct).ConfigureAwait(false);
        return await WriteUsageAsync(error, UsageExitCode, ct).ConfigureAwait(false);
    }

    private static async Task<int> PackAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        if (!TryParsePackArgs(args, out var opts, out var help, out var errMsg))
        { await error.WriteLineAsync(errMsg.AsMemory(), ct).ConfigureAwait(false); return UsageExitCode; }
        if (help) { return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false); }
        var defaultPub = string.IsNullOrWhiteSpace(opts.Publisher) ? "local" : opts.Publisher.Trim();
        var (normId, pub, slug) = NormalizeSkillIdentity(opts.SkillId!, defaultPub);
        var shipped = SkillCliVerification.FindShippedSkill(opts.SkillId!);
        if (shipped is not null && string.IsNullOrWhiteSpace(opts.Publisher) && !opts.SkillId!.Contains('/', StringComparison.Ordinal))
        { normId = shipped.Manifest.SkillId; pub = shipped.Manifest.Publisher; }
        var csrExpertise = await ExportScopedExpertiseAsync(opts.HomePath, opts.BrainId, normId, slug, opts.MasterKeyB64, shipped is null, ct).ConfigureAwait(false);
        if (shipped is null && csrExpertise is null)
        { await error.WriteLineAsync($"Skill '{normId}' was not found in ShippedSkillCatalog and no Graph B CSR expertise was available.".AsMemory(), ct).ConfigureAwait(false); return 1; }
        var bundle = SkillCliVerification.BuildPackagedBundle(shipped, csrExpertise, opts.SkillId!, normId, pub, slug, opts.Version, opts.Publisher);
        ISkillSignerTrustStore packTrustStore = InMemorySkillSignerTrustStore.TryParsePublicKeyHex(bundle.EvalCertificate?.SignerPublicKey, out var packPub)
            ? InMemorySkillSignerTrustStore.ForSinglePublisherKey(bundle.Manifest.Publisher, packPub)
            : InMemorySkillSignerTrustStore.Empty;
        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, null, requireSigned: true, requireFeatureFiles: true, trustStore: packTrustStore);
        if (!scan.Passed) { await WriteErrorsAsync(error, $"Skill '{bundle.Manifest.SkillId}' failed privacy & safety scan:", scan.Findings, ct).ConfigureAwait(false); return 1; }
        return await WritePackedBundleAsync(bundle, slug, opts.OutputPath, output, ct).ConfigureAwait(false);
    }

    private static async Task<int> VerifyAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
    {
        if (!TryParseVerifyArgs(args, out var bundlePath, out var allowUnsigned, out var help, out var errMsg))
        { await error.WriteLineAsync(errMsg.AsMemory(), ct).ConfigureAwait(false); return UsageExitCode; }
        if (help) { return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false); }
        var (ok, bundle, bytes, findings) = await SkillCliVerification.VerifyBundleFileAsync(bundlePath!, allowUnsigned, ct).ConfigureAwait(false);
        if (!ok || bundle is null) { await WriteErrorsAsync(error, $"Verification FAILED for '{bundlePath}':", findings, ct).ConfigureAwait(false); return 1; }
        var status = !string.IsNullOrWhiteSpace(bundle.PublisherSignatureBase64) ? "ed25519-verified" : "unsigned";
        await WriteSummaryAsync(output, $"Verified SkillBundle: {bundle.Manifest.SkillId} v{bundle.Manifest.Version} ({status})", bundle, bytes.Length, null, ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> PublishAsync(string[] args, TextWriter output, TextWriter error, SkillPublishHttpPostAsync? httpPost, CancellationToken ct)
    {
        if (!TryParsePublishArgs(args, out var bundlePath, out var url, out var token, out var allowUnsigned, out var help, out var errMsg))
        { await error.WriteLineAsync(errMsg.AsMemory(), ct).ConfigureAwait(false); return UsageExitCode; }
        if (help) { return await WriteUsageAsync(output, 0, ct).ConfigureAwait(false); }
        var (ok, bundle, bytes, findings) = await SkillCliVerification.VerifyBundleFileAsync(bundlePath!, allowUnsigned, ct).ConfigureAwait(false);
        if (!ok || bundle is null) { await WriteErrorsAsync(error, $"Publish refused; local verification FAILED for '{bundlePath}':", findings, ct).ConfigureAwait(false); return 1; }
        if (string.IsNullOrWhiteSpace(url)) { return await WriteDryRunAsync(output, bundlePath!, bundle, bytes.Length, ct).ConfigureAwait(false); }
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var baseUri) || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        { await error.WriteLineAsync($"Invalid --url '{url}': must be an absolute http:// or https:// URI.".AsMemory(), ct).ConfigureAwait(false); return UsageExitCode; }
        if (httpPost is null) { await error.WriteLineAsync("No HTTP publish transport was provided by the CLI host.".AsMemory(), ct).ConfigureAwait(false); return 1; }
        var endpoint = $"{baseUri.AbsoluteUri.TrimEnd('/')}/api/marketplace/skills";
        var (statusCode, body) = await httpPost(endpoint, bytes, token, ct).ConfigureAwait(false);
        if (statusCode is < 200 or >= 300) { await error.WriteLineAsync($"Publish failed ({statusCode}) at {endpoint}: {body}".AsMemory(), ct).ConfigureAwait(false); return 1; }
        await output.WriteLineAsync($"Published '{bundle.Manifest.SkillId}' v{bundle.Manifest.Version} ({bundle.Sha256}) to {endpoint}.".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> WritePackedBundleAsync(SoftwareSkillPackage bundle, string slug, string? outputPath, TextWriter output, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        var resolved = string.IsNullOrWhiteSpace(outputPath) ? Path.GetFullPath($"{slug}-{bundle.Manifest.Version}.intochatskill") : Path.GetFullPath(outputPath.Trim());
        if (Path.GetDirectoryName(resolved) is { Length: > 0 } dir) { Directory.CreateDirectory(dir); }
        await File.WriteAllBytesAsync(resolved, bytes, ct).ConfigureAwait(false);
        await WriteSummaryAsync(output, $"Packed SkillBundle: {bundle.Manifest.SkillId} v{bundle.Manifest.Version}", bundle, bytes.Length, resolved, ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task WriteSummaryAsync(TextWriter output, string header, SoftwareSkillPackage b, int len, string? resolvedOut, CancellationToken ct)
    {
        await output.WriteLineAsync(header.AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Sha256   : {b.Sha256}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Size     : {len / 1024.0:F1} KiB ({len} bytes)".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Contents : {b.CompiledHeads.Length} heads, {b.Expertise?.Zettels?.Length ?? 0} zettels, {b.Expertise?.Rules?.Length ?? 0} rules, {b.Scripts.Length} scripts, {b.FeatureFiles.Length} features".AsMemory(), ct).ConfigureAwait(false);
        if (resolvedOut is not null) { await output.WriteLineAsync($"  Output   : {resolvedOut}".AsMemory(), ct).ConfigureAwait(false); }
    }

    private static async Task<int> WriteDryRunAsync(TextWriter output, string bundlePath, SoftwareSkillPackage bundle, int len, CancellationToken ct)
    {
        await output.WriteLineAsync($"Dry-run validated '{bundlePath}' ({bundle.Manifest.SkillId} v{bundle.Manifest.Version}, Sha256={bundle.Sha256}, {len / 1024.0:F1} KiB).".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync("No --url supplied; skipping remote upload. To publish to a live Kernel, run:".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  dotnet run intochat.cs skill publish \"{bundlePath}\" --url http://127.0.0.1:5080 [--token <bearer>]".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task WriteErrorsAsync(TextWriter error, string header, IEnumerable<string> findings, CancellationToken ct)
    {
        await error.WriteLineAsync(header.AsMemory(), ct).ConfigureAwait(false);
        foreach (var f in findings) { await error.WriteLineAsync($"  - {f}".AsMemory(), ct).ConfigureAwait(false); }
    }

    private static (string Normalized, string Publisher, string Slug) NormalizeSkillIdentity(string rawId, string defaultPub)
    {
        var t = rawId.Trim().Trim('/');
        var s = t.IndexOf('/', StringComparison.Ordinal);
        return s > 0 && s < t.Length - 1 ? ($"{t[..s].Trim()}/{t[(s + 1)..].Trim()}", t[..s].Trim(), t[(s + 1)..].Trim()) : ($"{defaultPub}/{t}", defaultPub, t);
    }

    private sealed record PackOpts(string? SkillId, string? Version, string? OutputPath, string? HomePath, string BrainId, string? Publisher, string? MasterKeyB64);

    private static bool TryParsePackArgs(string[] args, out PackOpts opts, out bool help, out string error)
    {
        string? skillId = null, ver = null, outP = null, homeP = null, pub = null;
        string brainId = IntoChatOSNames.DefaultOwnerBrainId;
        var mk = Environment.GetEnvironmentVariable("INTOCHAT_MASTER_KEY_BASE64");
        help = false; error = string.Empty;
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--version" when i + 1 < args.Length: ver = args[++i]; break;
                case "--output" or "-o" when i + 1 < args.Length: outP = args[++i]; break;
                case "--home" when i + 1 < args.Length: homeP = args[++i]; break;
                case "--brain" when i + 1 < args.Length: brainId = args[++i]; break;
                case "--publisher" when i + 1 < args.Length: pub = args[++i]; break;
                case "--master-key" when i + 1 < args.Length: mk = args[++i]; break;
                case "--help" or "-h": help = true; opts = new(skillId, ver, outP, homeP, brainId, pub, mk); return true;
                default:
                    if (a.StartsWith('-')) { error = $"Unknown option '{a}' for 'skill pack'."; opts = new(skillId, ver, outP, homeP, brainId, pub, mk); return false; }
                    if (skillId is null) { skillId = a; }
                    else { error = $"Unexpected argument '{a}' for 'skill pack'."; opts = new(skillId, ver, outP, homeP, brainId, pub, mk); return false; }
                    break;
            }
        }
        opts = new(skillId, ver, outP, homeP, brainId, pub, mk);
        if (string.IsNullOrWhiteSpace(skillId)) { error = "Missing required <skillId> for 'skill pack'."; return false; }
        return true;
    }

    private static bool TryParseVerifyArgs(string[] args, out string? bundlePath, out bool allowUnsigned, out bool help, out string error)
    {
        bundlePath = null; allowUnsigned = false; help = false; error = string.Empty;
        foreach (var a in args)
        {
            switch (a.ToLowerInvariant())
            {
                case "--allow-unsigned": allowUnsigned = true; break;
                case "--help" or "-h": help = true; return true;
                default:
                    if (a.StartsWith('-')) { error = $"Unknown option '{a}' for 'skill verify'."; return false; }
                    if (bundlePath is null) { bundlePath = a; }
                    else { error = $"Unexpected argument '{a}' for 'skill verify'."; return false; }
                    break;
            }
        }
        if (string.IsNullOrWhiteSpace(bundlePath)) { error = "Missing required <bundlePath> for 'skill verify'."; return false; }
        return true;
    }

    private static bool TryParsePublishArgs(string[] args, out string? bundlePath, out string? url, out string? token, out bool allowUnsigned, out bool help, out string error)
    {
        bundlePath = null; url = null; token = Environment.GetEnvironmentVariable("INTOCHAT_OS_TOKEN"); allowUnsigned = false; help = false; error = string.Empty;
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--url" when i + 1 < args.Length: url = args[++i]; break;
                case "--token" when i + 1 < args.Length: token = args[++i]; break;
                case "--allow-unsigned": allowUnsigned = true; break;
                case "--help" or "-h": help = true; return true;
                default:
                    if (a.StartsWith('-')) { error = $"Unknown option '{a}' for 'skill publish'."; return false; }
                    if (bundlePath is null) { bundlePath = a; }
                    else { error = $"Unexpected argument '{a}' for 'skill publish'."; return false; }
                    break;
            }
        }
        if (string.IsNullOrWhiteSpace(bundlePath)) { error = "Missing required <bundlePath> for 'skill publish'."; return false; }
        return true;
    }

    private static Task<GiExportedExpertisePack?> ExportScopedExpertiseAsync(
        string? homePath, string brainId, string normalizedSkillId, string slug, string? masterKeyBase64, bool isShippedNull, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(homePath) && !isShippedNull) { return Task.FromResult<GiExportedExpertisePack?>(null); }
        var cfgDict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(homePath)) { cfgDict[IntoChatOSNames.HomeKey] = homePath; }
        var home = SovereignHome.Resolve(new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build());
        if (!File.Exists(home.BrainGraphBCsrPath(brainId))) { return Task.FromResult<GiExportedExpertisePack?>(null); }
        _ = (masterKeyBase64, normalizedSkillId, slug, ct);
        return Task.FromResult<GiExportedExpertisePack?>(null);
    }
}
