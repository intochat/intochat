using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;

namespace IntoChat.OS.Modules.AI.Decisions;

internal sealed class DecisionGateEngine(TimeProvider clock)
{
    private const int MaxStoredOutcomes = 4096;
    private const int AutoRecompileInterval = 8;
    private const int ColdStartAutoCompileMinOutcomes = 3;
    private const int MaxCachedDomains = 128;
    internal const string DefaultRepresentation = DecisionGateScorer.DefaultRepresentation;

    private readonly EntityPerceptionService _perception = new();
    private readonly DomainCaches _caches = new(MaxCachedDomains);
    private int _cacheVersion = -1;

    internal sealed class DomainCaches(int maxDomains)
    {
        public BoundedDomainCache<CompiledDecisionHead> Compiled { get; } = new(maxDomains);
        public BoundedDomainCache<SimdOutcomeSlab> OutcomeSlabs { get; } = new(maxDomains);
        public BoundedDomainCache<SimdOutcomeSlab> CentroidSlabs { get; } = new(maxDomains);
        public BoundedDomainCache<float> CentroidOodFloors { get; } = new(maxDomains);
        public BoundedDomainCache<List<CompiledSkillOverlay>> SkillOverlaysByDomain { get; } = new(maxDomains);
        public BoundedDomainCache<HashSet<string>> DomainToSkillIds { get; } = new(maxDomains);

        public void Clear()
        {
            Compiled.Clear();
            OutcomeSlabs.Clear();
            CentroidSlabs.Clear();
            CentroidOodFloors.Clear();
            SkillOverlaysByDomain.Clear();
            DomainToSkillIds.Clear();
        }
    }

    internal sealed record LocalEvalOutcome(
        string CanonicalDomain,
        bool Hit,
        string? ChosenAction,
        double Confidence,
        string? Source,
        bool IsCalibrated);

    public LocalEvalOutcome EvaluateLocal(DecisionGateState state, DecisionStimulus stimulus)
    {
        var domain = CanonicalizeOutcomeDomain(stimulus.Domain, state.SkillHeads ?? []);
        EnsureCachesUpToDate(state);

        var hasVec = stimulus.FeatureVector is { Length: > 0 };
        var featureVec = hasVec ? DecisionGateScorer.NormalizeCopy(stimulus.FeatureVector!) : HybridMemoryEmbedder.LocalDeterministicEmbed(stimulus.ContextText ?? string.Empty);
        var rep = !string.IsNullOrWhiteSpace(stimulus.VectorRepresentation) ? stimulus.VectorRepresentation.Trim() : (hasVec ? $"vec-{featureVec.Length}" : DefaultRepresentation);
        if (!string.IsNullOrWhiteSpace(stimulus.ContextText) && (string.Equals(rep, EntityPerceptionService.CodeStackRepresentation, StringComparison.Ordinal) || domain.StartsWith("swe.", StringComparison.OrdinalIgnoreCase) || domain.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase) || domain.StartsWith("into.flutter.", StringComparison.OrdinalIgnoreCase)) && !Resonance.Domain.GiPreflightService.HasEngineeringIntent(stimulus.ContextText)) { return new LocalEvalOutcome(domain, false, null, 0.0, null, false); }
        var queryTag = new VectorTag(hasVec ? rep : DecisionGateScorer.DefaultEncoder, 1, rep, featureVec.Length, ["context"]);

        if (DecisionGateScorer.TryEvalPersonalHead(_caches, domain, featureVec, hasVec ? stimulus.VectorRepresentation : null, stimulus.CandidateActions, out var head, out var personalHit))
        {
            return personalHit;
        }

        if (head is null && DecisionGateScorer.TryEvalSkillOverlays(_caches, domain, featureVec, hasVec ? stimulus.VectorRepresentation : null, stimulus.CandidateActions, out var skillHit))
        {
            return skillHit;
        }

        return DecisionGateScorer.TryEvalOutcomeSlab(_caches, domain, featureVec, hasVec, queryTag, stimulus.CandidateActions, head?.IsCalibrated ?? false);
    }

    public (List<CompiledDecisionHeadDto> Candidates, int MaxCompiledVersion) SelectBatchCandidates(
        DecisionGateState state,
        string? vectorRepresentation,
        bool includeEngineeringDomains)
    {
        EnsureCachesUpToDate(state);
        var personal = state.Heads ?? [];
        var activeSkills = (state.SkillHeads ?? [])
            .Where(static s => !s.Inhibited)
            .Select(static s => string.IsNullOrWhiteSpace(s.Head.OwnerSkillId) ? s.Head with { OwnerSkillId = s.SkillId } : s.Head)
            .ToArray();
        var allHeads = activeSkills.Length == 0 ? personal : [.. personal, .. activeSkills];

        var maxVersion = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<CompiledDecisionHeadDto>(allHeads.Length);
        foreach (var h in allHeads.OrderByDescending(static x => x.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase)))
        {
            var idx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && int.TryParse(h.HeadId[(idx + ":compiled:v".Length)..], out var v) && v > maxVersion) { maxVersion = v; }
            if (string.IsNullOrWhiteSpace(h.Domain) || !seen.Add(h.Domain)) { continue; }
            if (!includeEngineeringDomains && h.Domain.StartsWith("swe.", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (string.IsNullOrWhiteSpace(h.Representation) || string.Equals(h.Representation, vectorRepresentation, StringComparison.Ordinal) || string.Equals(h.Representation, DefaultRepresentation, StringComparison.Ordinal))
            {
                candidates.Add(h);
            }
        }

        return (candidates, maxVersion);
    }

    public async Task<(DecisionGateState NextState, string Domain, bool ShouldAutoCompile, int NextSinceCompile, int CurrentCompileVersion, string? ActiveHeadId)> PrepareOutcomeAsync(
        DecisionGateState state,
        DecisionOutcome outcome,
        CancellationToken ct)
    {
        var domain = CanonicalizeOutcomeDomain(outcome.Domain, state.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(state.SkillHeads ?? [], domain, outcome.Action);
        var existing = state.Outcomes ?? [];
        var existingDomainOutcome = existing.LastOrDefault(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var expectedRep = existingDomainOutcome?.Representation ?? matchingSkills.FirstOrDefault()?.Head.Representation ?? (string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? null : outcome.VectorRepresentation.Trim());
        var (vector, representation) = await ResolveOutcomeVectorAsync(outcome, expectedRep, ct).ConfigureAwait(false);

        ValidateOutcomeTag(domain, existingDomainOutcome, outcome.VectorRepresentation, representation, vector.Length);
        var record = new DecisionOutcomeRecord(domain, outcome.ContextText ?? string.Empty, outcome.Action.Trim(), Math.Clamp(outcome.OutcomeScore, -1.0, 1.0), vector, representation, clock.GetUtcNow().ToUnixTimeMilliseconds());
        var updatedOutcomes = existing.Length >= MaxStoredOutcomes ? [.. existing.Skip(existing.Length - MaxStoredOutcomes + 1), record] : (DecisionOutcomeRecord[])[.. existing, record];
        var (counters, nextSince, compileVer) = IncrementCounter(state.DomainCounts ?? [], domain);

        var next = state with { Version = state.Version + 1, Outcomes = updatedOutcomes, DomainCounts = counters };
        var existingHead = (next.Heads ?? []).FirstOrDefault(h => string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var domainCount = updatedOutcomes.Count(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var shouldCompile = (existingHead is null && domainCount >= ColdStartAutoCompileMinOutcomes) || nextSince >= AutoRecompileInterval;
        return (next, domain, shouldCompile, nextSince, compileVer, existingHead?.HeadId ?? matchingSkills.FirstOrDefault()?.Head.HeadId);
    }

    public (DecisionGateState NextState, CompiledDecisionHeadDto Dto, string NormalizedDomain) CompileHeadState(
        DecisionGateState state,
        string domain)
    {
        var normalizedDomain = CanonicalizeOutcomeDomain(domain, state.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(state.SkillHeads ?? [], normalizedDomain, actionHint: null);
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalizedDomain };
        foreach (var s in matchingSkills) { if (!string.IsNullOrWhiteSpace(s.SkillDomainKey)) { covered.Add(s.SkillDomainKey); } }

        var domainOutcomes = (state.Outcomes ?? []).Where(o => covered.Contains(o.Domain) && o.Vector.Length > 0).ToArray();
        if (domainOutcomes.Length == 0 && matchingSkills.Length == 0)
        {
            throw new InvalidOperationException($"No recorded outcomes exist for domain '{normalizedDomain}' to compile a decision head.");
        }

        var prevCounter = (state.DomainCounts ?? []).FirstOrDefault(c => string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase));
        var nextVersion = (prevCounter?.CompileCount ?? 0) + 1;
        var matchingSkillId = (state.SkillHeads ?? []).FirstOrDefault(s => string.Equals(s.SkillId, normalizedDomain, StringComparison.OrdinalIgnoreCase) || string.Equals(s.SkillDomainKey, normalizedDomain, StringComparison.OrdinalIgnoreCase))?.SkillId;
        var (dto, _) = DecisionHeadCompiler.BuildCompiledDto(normalizedDomain, nextVersion, matchingSkillId, domainOutcomes, matchingSkills);

        var heads = (state.Heads ?? []).Where(h => !string.Equals(h.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)).Append(dto).ToArray();
        var counters = (state.DomainCounts ?? []).Where(c => !string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)).Append(new DomainRecompileCounter(normalizedDomain, 0) { CompileCount = nextVersion }).ToArray();
        return (state with { Version = state.Version + 1, Heads = heads, DomainCounts = counters }, dto, normalizedDomain);
    }

    public void EnsureCachesUpToDate(DecisionGateState state)
    {
        if (_cacheVersion == state.Version) { return; }
        _caches.Clear();
        foreach (var dto in state.Heads ?? []) { _caches.Compiled.Set(dto.Domain, DecisionHeadCompiler.FromDto(dto)); }
        DecisionGateScorer.CacheSkillOverlays(_caches, state.SkillHeads ?? []);
        foreach (var g in (state.Outcomes ?? []).GroupBy(static o => o.Domain, StringComparer.Ordinal)) { DecisionGateScorer.RebuildDomainSlabs(_caches, g.Key, [.. g]); }
        foreach (var (headDomain, compiledHead) in _caches.Compiled.Items) { DecisionGateScorer.MergeSkillOverlayCentroids(_caches, headDomain, compiledHead); }
        _cacheVersion = state.Version;
    }

    public void InvalidateCaches() => _cacheVersion = -1;

    public void InvalidateDomainCache(string domain, DecisionGateState state)
    {
        if (string.IsNullOrWhiteSpace(domain)) { return; }
        var normalized = NormalizeDomain(domain);
        var items = (state.Outcomes ?? []).Where(o => string.Equals(o.Domain, normalized, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (items.Length > 0) { DecisionGateScorer.RebuildDomainSlabs(_caches, normalized, items); }
    }

    internal static string NormalizeDomain(string domain) => domain.Trim();

    private async Task<(float[] Vector, string Rep)> ResolveOutcomeVectorAsync(DecisionOutcome outcome, string? expectedRep, CancellationToken ct)
    {
        if (outcome.FeatureVector is { Length: > 0 })
        {
            var vec = DecisionGateScorer.NormalizeCopy(outcome.FeatureVector);
            var rep = !string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? outcome.VectorRepresentation.Trim() : $"vec-{vec.Length}";
            return (vec, rep);
        }

        if (string.Equals(expectedRep, EntityPerceptionService.CodeStackRepresentation, StringComparison.Ordinal))
        {
            var p = await _perception.InspectCodeTaskAsync(string.Empty, outcome.ContextText ?? string.Empty, ct).ConfigureAwait(false);
            return (DecisionGateScorer.NormalizeCopy(p.Vector), EntityPerceptionService.CodeStackRepresentation);
        }

        if (string.Equals(expectedRep, EntityPerceptionService.ImageSpectralRepresentation, StringComparison.Ordinal))
        {
            var p = await _perception.InspectImageAsync(outcome.ContextText ?? string.Empty, ct).ConfigureAwait(false);
            return (DecisionGateScorer.NormalizeCopy(p.Vector), EntityPerceptionService.ImageSpectralRepresentation);
        }

        return (HybridMemoryEmbedder.LocalDeterministicEmbed(outcome.ContextText ?? string.Empty), !string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? outcome.VectorRepresentation.Trim() : DefaultRepresentation);
    }

    private static void ValidateOutcomeTag(string domain, DecisionOutcomeRecord? existing, string? rawRep, string resolvedRep, int dim)
    {
        if (existing is not null && (existing.Vector.Length != dim || (!string.IsNullOrWhiteSpace(rawRep) && !string.Equals(existing.Representation, resolvedRep, StringComparison.Ordinal))))
        {
            throw new InvalidOperationException($"VectorTag mismatch recording outcome for domain '{domain}': expected ({existing.Representation}, dim={existing.Vector.Length}), got ({resolvedRep}, dim={dim}).");
        }
    }

    private static (DomainRecompileCounter[] Counters, int NextSince, int CompileCount) IncrementCounter(DomainRecompileCounter[] existing, string domain)
    {
        var list = existing.ToList();
        var idx = list.FindIndex(c => string.Equals(c.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var prev = idx >= 0 ? list[idx] : new DomainRecompileCounter(domain, 0);
        var nextSince = prev.OutcomesSinceCompile + 1;
        var updated = prev with { Domain = domain, OutcomesSinceCompile = nextSince };
        if (idx >= 0) { list[idx] = updated; } else { list.Add(updated); }
        return ([.. list], nextSince, prev.CompileCount);
    }

    private static string NormalizeSkillAlias(string value)
    {
        var trimmed = value.Trim().ToLowerInvariant();
        if (trimmed.StartsWith("skill:", StringComparison.Ordinal)) { trimmed = trimmed["skill:".Length..]; }
        var slash = trimmed.IndexOf('/');
        return slash >= 0 && slash + 1 < trimmed.Length ? trimmed[(slash + 1)..] : trimmed;
    }

    private static string CanonicalizeOutcomeDomain(string rawDomain, SkillMountedHead[] skillHeads)
    {
        var clean = NormalizeDomain(rawDomain);
        if (skillHeads.Length == 0) { return clean; }
        var cleanAlias = NormalizeSkillAlias(clean);
        var match = skillHeads.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.SkillId) && string.Equals(NormalizeSkillAlias(s.SkillId), cleanAlias, StringComparison.OrdinalIgnoreCase));
        return match is not null ? match.SkillId : clean;
    }

    private static SkillMountedHead[] FindMatchingSkillHeads(SkillMountedHead[] skillHeads, string normalizedDomain, string? actionHint)
    {
        if (skillHeads.Length == 0) { return []; }
        var cleanAlias = NormalizeSkillAlias(normalizedDomain);
        var matches = skillHeads.Where(s => !s.Inhibited && (
            string.Equals(s.SkillDomainKey, normalizedDomain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Head.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.SkillId, normalizedDomain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(NormalizeSkillAlias(s.SkillId), cleanAlias, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (matches.Length <= 1 || string.IsNullOrWhiteSpace(actionHint)) { return matches; }
        var cleanAction = actionHint.Trim();
        var actionMatched = matches.Where(s => s.Head.Actions.Contains(cleanAction, StringComparer.OrdinalIgnoreCase) || s.PrototypeActions.Contains(cleanAction, StringComparer.OrdinalIgnoreCase)).ToArray();
        return actionMatched.Length > 0 ? actionMatched : matches;
    }
}
