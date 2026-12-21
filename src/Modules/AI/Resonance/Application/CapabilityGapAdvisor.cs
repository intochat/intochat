using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

public sealed record CapabilityCandidate(
    string Kind, string Id, string Title, string Summary, string[] RequiredContracts, string[] Tags, string? Sha256, double TrustScore, string? Icon = null);

public sealed record CapabilityInstallProposal(
    string Kind, string Id, string Title, string? Sha256, string[] RequiredRights, double TrustScore, string Summary, string DeepLink, bool RequiresPersonConsent = true);

public sealed class CapabilityGapAdvisor
{
    private static readonly TimeSpan LookupBudget = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan CatalogCacheTtl = TimeSpan.FromSeconds(30);
    private static readonly char[] TokenSeparators = [' ', '\t', '\r', '\n', ',', ';', ':', '/', '\\', '(', ')', '[', ']', '"', '\''];
    private static readonly string[] UnhandledExtensionHints = [".xlsx", ".xls", ".psd", ".ai", ".fig", ".sketch", ".heic", ".avif", ".webp", ".tiff", ".wav", ".flac", ".mp4", ".mov"];

    private readonly TimeProvider _clock;
    private readonly Lock _cacheLock = new();
    private CapabilityCandidate[] _cachedCatalog = [];
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;

    public CapabilityGapAdvisor(TimeProvider? clock = null) { _clock = clock ?? TimeProvider.System; }

    public async Task<CapabilityInstallProposal?> DetectGapsAsync(
        BrainId brain, string query, bool decisionGateAbstained, IReadOnlyCollection<string> matchedSkills,
        string[]? detectedSdks, IServiceProvider? services, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) { return null; }
        if (!HasUnhandledExtensionHint(query, detectedSdks) && (!decisionGateAbstained || matchedSkills.Count > 0)) { return null; }

        using var budgetCts = new CancellationTokenSource(LookupBudget, _clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, budgetCts.Token);
        try { return await DetectWithinBudgetAsync(brain, query, services, linkedCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"CapabilityGapAdvisor lookup skipped: {ex.Message}");
            return null;
        }
    }

    public IReadOnlyList<(CapabilityCandidate Candidate, double Score)> RankCandidates(
        string query, IReadOnlyList<CapabilityCandidate> candidates, IReadOnlySet<string>? installedIds = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (string.IsNullOrWhiteSpace(query) || candidates.Count == 0) { return []; }
        var tokens = TokenizeQuery(query);
        if (tokens.Count == 0) { return []; }

        var ranked = new List<(CapabilityCandidate Candidate, double Score)>();
        foreach (var candidate in candidates)
        {
            if (installedIds is not null && installedIds.Contains(candidate.Id)) { continue; }
            var score = ScoreCandidate(candidate, tokens);
            if (score > 0d) { ranked.Add((candidate, score)); }
        }

        return [.. ranked.OrderByDescending(static r => r.Score).ThenByDescending(static r => r.Candidate.TrustScore).ThenBy(static r => r.Candidate.Id, StringComparer.Ordinal)];
    }

    public CapabilityInstallProposal BuildInstallProposal(CapabilityCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var deepLink = $"os://marketplace/{Uri.EscapeDataString(candidate.Kind)}/{Uri.EscapeDataString(candidate.Id)}";
        return new CapabilityInstallProposal(candidate.Kind, candidate.Id, candidate.Title, candidate.Sha256, candidate.RequiredContracts,
            Math.Clamp(candidate.TrustScore, 0d, 1d), candidate.Summary, deepLink, RequiresPersonConsent: true);
    }

    public static string FormatProposalInstruction(CapabilityInstallProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return $"[CapabilityGapProposal: kind={proposal.Kind}, id={proposal.Id}, title={proposal.Title}, sha256={proposal.Sha256 ?? "unsigned"}, trust={proposal.TrustScore:0.00}, deepLink={proposal.DeepLink}, requiresPersonConsent=true] — Suggest this option to the user for consent-gated installation; never auto-install.";
    }

    private async Task<CapabilityInstallProposal?> DetectWithinBudgetAsync(BrainId brain, string query, IServiceProvider? services, CancellationToken ct)
    {
        var candidates = await LoadCatalogAsync(services, ct).ConfigureAwait(false);
        if (candidates.Length == 0) { return null; }
        var ranked = RankCandidates(query, candidates, installedIds: null);
        if (ranked.Count == 0) { return null; }
        var selected = await SelectFirstUninstalledAsync(brain, services, ranked, ct).ConfigureAwait(false);
        return selected is null ? null : BuildInstallProposal(selected);
    }

    private static bool HasUnhandledExtensionHint(string query, string[]? detectedSdks)
        => UnhandledExtensionHints.Any(ext => query.Contains(ext, StringComparison.OrdinalIgnoreCase))
            || (detectedSdks is { Length: > 0 } && detectedSdks.Any(static s => s.Contains("missing:", StringComparison.OrdinalIgnoreCase)));

    private async Task<CapabilityCandidate[]> LoadCatalogAsync(IServiceProvider? services, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        lock (_cacheLock) { if (_cachedCatalog.Length > 0 && now - _cachedAt < CatalogCacheTtl) { return _cachedCatalog; } }
        var marketplace = services?.GetService<IMarketplace>() ?? TryGetMarketplaceGrain(services);
        if (marketplace is null) { return []; }

        var list = new List<CapabilityCandidate>();
        AddSkillCandidates(list, await marketplace.ListSkills().WaitAsync(ct).ConfigureAwait(false));
        AddAppCandidates(list, await marketplace.List().WaitAsync(ct).ConfigureAwait(false));
        var snapshot = list.ToArray();
        lock (_cacheLock) { _cachedCatalog = snapshot; _cachedAt = _clock.GetUtcNow(); }
        return snapshot;
    }

    private static void AddSkillCandidates(List<CapabilityCandidate> list, SkillManifest[] skills)
    {
        foreach (var s in skills)
        {
            list.Add(new CapabilityCandidate("skill", s.SkillId, s.Title, s.Summary, s.RequiredEntityContracts, [s.Category, s.SkillId, .. s.RequiredEntityContracts], s.Sha256, 0.90));
        }
    }

    private static void AddAppCandidates(List<CapabilityCandidate> list, MarketplaceListing[] apps)
    {
        foreach (var a in apps)
        {
            var contracts = a.Requires?.Capabilities ?? [];
            list.Add(new CapabilityCandidate("app", $"{a.Publisher}/{a.Name}", a.Title, a.Description, contracts, [a.Name, a.Publisher, .. contracts], null, 0.85, a.Icon));
        }
    }

    private static IMarketplace? TryGetMarketplaceGrain(IServiceProvider? services)
    {
        if (services?.GetService<INeuronProxies>() is not { } proxies) { return null; }
        try { return proxies.Get<IMarketplace>(new NeuronId(new BrainId("owner"), "apps.marketplace", IMarketplace.Key)); }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }

    private static async Task<CapabilityCandidate?> SelectFirstUninstalledAsync(
        BrainId brain, IServiceProvider? services, IReadOnlyList<(CapabilityCandidate Candidate, double Score)> ranked, CancellationToken ct)
    {
        if (services?.GetService<ICapabilitySatisfaction>() is not { } satisfaction) { return ranked[0].Candidate; }
        foreach (var (candidate, _) in ranked)
        {
            if (!await satisfaction.Satisfied(brain.Value, candidate.Id, ct).ConfigureAwait(false)) { return candidate; }
        }
        return null;
    }

    private static HashSet<string> TokenizeQuery(string query)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in query.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Length >= 3) { _ = set.Add(raw); }
            var dotIdx = raw.LastIndexOf('.');
            if (dotIdx >= 0 && dotIdx < raw.Length - 1)
            {
                _ = set.Add(raw[dotIdx..]);
                if (raw.Length - dotIdx - 1 >= 3) { _ = set.Add(raw[(dotIdx + 1)..]); }
            }
        }
        return set;
    }

    private static double ScoreCandidate(CapabilityCandidate candidate, HashSet<string> tokens)
    {
        var score = 0d;
        foreach (var tag in candidate.Tags) { if (!string.IsNullOrWhiteSpace(tag) && tokens.Any(t => tag.Contains(t, StringComparison.OrdinalIgnoreCase))) { score += 3.0; } }
        foreach (var contract in candidate.RequiredContracts) { if (!string.IsNullOrWhiteSpace(contract) && tokens.Any(t => contract.Contains(t, StringComparison.OrdinalIgnoreCase))) { score += 2.5; } }
        foreach (var token in tokens) { if (candidate.Title.Contains(token, StringComparison.OrdinalIgnoreCase) || candidate.Summary.Contains(token, StringComparison.OrdinalIgnoreCase)) { score += 2.0; } }
        return score > 0d ? score + (0.5 * Math.Clamp(candidate.TrustScore, 0d, 1d)) : 0d;
    }
}
