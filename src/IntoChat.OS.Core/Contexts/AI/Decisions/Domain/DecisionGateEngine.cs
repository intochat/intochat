using System.Collections.Concurrent;
using DigitalBrain.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;

namespace IntoChat.OS.Modules.AI.Decisions;

internal sealed class DecisionGateEngine(TimeProvider clock)
{
    private const int MaxStoredOutcomes = 4096;
    private const int AutoRecompileInterval = 8;
    private const int ColdStartAutoCompileMinOutcomes = 3;
    private const int CurrentReaderRevision = 1;
    private const string DefaultEncoder = "deterministic-384";
    internal const string DefaultRepresentation = "aligned-384";

    private sealed record CompiledSkillOverlay(
        string SkillId,
        CompiledDecisionHead Head,
        SimdOutcomeSlab? CentroidSlab,
        float OodFloor);

    private readonly EntityPerceptionService _perception = new();
    private readonly ConcurrentDictionary<string, CompiledDecisionHead> _compiledCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SimdOutcomeSlab> _outcomeSlabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SimdOutcomeSlab> _centroidSlabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, float> _centroidOodFloors = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, List<CompiledSkillOverlay>> _skillOverlaysByDomain = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HashSet<string>> _domainToSkillIds = new(StringComparer.OrdinalIgnoreCase);
    private int _cacheVersion = -1;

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

        var hasExplicitVector = stimulus.FeatureVector is { Length: > 0 };
        var featureVec = hasExplicitVector
            ? NormalizeCopy(stimulus.FeatureVector!)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(stimulus.ContextText ?? string.Empty);
        var representation = !string.IsNullOrWhiteSpace(stimulus.VectorRepresentation)
            ? stimulus.VectorRepresentation.Trim()
            : (hasExplicitVector ? $"vec-{featureVec.Length}" : DefaultRepresentation);
        var queryTag = new VectorTag(
            Encoder: hasExplicitVector ? representation : DefaultEncoder,
            ReaderRevision: CurrentReaderRevision,
            Representation: representation,
            Dimensions: featureVec.Length,
            Fields: ["context"]);

        // 1. Fast path: compiled personal Venn decision head (< 0.5 ms)
        if (TryResolvePersonalHead(domain, featureVec.Length, hasExplicitVector ? stimulus.VectorRepresentation : null, out var head, out var headCacheDomain))
        {
            if (hasExplicitVector)
            {
                if (!string.IsNullOrWhiteSpace(stimulus.VectorRepresentation)
                    && !string.Equals(head.Tag.Representation, stimulus.VectorRepresentation.Trim(), StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"VectorTag Representation mismatch for domain '{domain}': expected '{head.Tag.Representation}', got '{stimulus.VectorRepresentation}'.");
                }

                if (featureVec.Length != head.Tag.Dimensions)
                {
                    throw new InvalidOperationException(
                        $"VectorTag Dimensions mismatch for domain '{domain}': expected {head.Tag.Dimensions}, got {featureVec.Length}.");
                }
            }

            if (featureVec.Length == head.Tag.Dimensions)
            {
                var passesOod = true;
                if (_centroidSlabs.TryGetValue(headCacheDomain, out var centroidSlab)
                    && centroidSlab.Count > 0
                    && centroidSlab.Dimensions == featureVec.Length)
                {
                    var oodHits = centroidSlab.ScoreTopK(featureVec, topK: 1);
                    var oodFloor = _centroidOodFloors.GetValueOrDefault(headCacheDomain, head.Tag.Dimensions <= 64 ? 0.50f : 0.16f);
                    if (oodHits.Length == 0 || oodHits[0].Similarity < oodFloor) { passesOod = false; }
                }

                if (passesOod)
                {
                    var headEval = head.Evaluate(featureVec, candidateActions: stimulus.CandidateActions);
                    if (!headEval.Abstained && !string.IsNullOrWhiteSpace(headEval.ChosenAction))
                    {
                        return new LocalEvalOutcome(domain, true, headEval.ChosenAction, headEval.Confidence, "venn-head", head.IsCalibrated);
                    }
                }
            }
        }

        // 1b. Active non-inhibited mounted skill overlay heads (< 0.5 ms)
        if (_skillOverlaysByDomain.TryGetValue(domain, out var skillOverlays) && skillOverlays.Count > 0)
        {
            HeadEvaluationResult? bestOverlayEval = null;
            CompiledSkillOverlay? bestOverlay = null;
            foreach (var overlay in skillOverlays)
            {
                var overlayHead = overlay.Head;
                if (hasExplicitVector
                    && !string.IsNullOrWhiteSpace(stimulus.VectorRepresentation)
                    && !string.Equals(overlayHead.Tag.Representation, stimulus.VectorRepresentation.Trim(), StringComparison.Ordinal))
                { continue; }
                if (featureVec.Length != overlayHead.Tag.Dimensions) { continue; }
                if (overlay.CentroidSlab is { Count: > 0 } cSlab && cSlab.Dimensions == featureVec.Length)
                {
                    var oodHits = cSlab.ScoreTopK(featureVec, topK: 1);
                    if (oodHits.Length == 0 || oodHits[0].Similarity < overlay.OodFloor) { continue; }
                }

                var eval = overlayHead.Evaluate(featureVec, candidateActions: stimulus.CandidateActions);
                if (!eval.Abstained && !string.IsNullOrWhiteSpace(eval.ChosenAction) && (bestOverlayEval is null || eval.Confidence > bestOverlayEval.Confidence))
                {
                    bestOverlayEval = eval;
                    bestOverlay = overlay;
                }
            }

            if (bestOverlayEval is not null && bestOverlay is not null && !string.IsNullOrWhiteSpace(bestOverlayEval.ChosenAction))
            {
                return new LocalEvalOutcome(domain, true, bestOverlayEval.ChosenAction, bestOverlayEval.Confidence, "venn-head", bestOverlay.Head.IsCalibrated);
            }
        }

        // 2. Outcome-store SIMD slab lookup
        if (_outcomeSlabs.TryGetValue(domain, out var slab) && slab.Count > 0)
        {
            if (hasExplicitVector && !string.IsNullOrWhiteSpace(stimulus.VectorRepresentation))
            {
                slab.Tag.EnsureCompatible(queryTag);
            }

            if (featureVec.Length == slab.Dimensions)
            {
                var baseMinCos = slab.Dimensions <= 64 ? 0.72f : 0.42f;
                var minCos = _centroidOodFloors.TryGetValue(domain, out var floor) ? MathF.Max(baseMinCos, floor) : baseMinCos;
                var hits = slab.ScoreTopK(featureVec, topK: 8);
                var allowed = stimulus.CandidateActions is { Length: > 0 } ? stimulus.CandidateActions.ToHashSet(StringComparer.Ordinal) : null;
                var bestScore = 0.0;
                string? bestAction = null;
                var actionScores = new Dictionary<string, (double WeightedSum, double WeightSum, float MaxSim)>(StringComparer.Ordinal);

                foreach (var hit in hits)
                {
                    if (hit.Similarity < minCos || hit.OutcomeScore <= 0.0) { continue; }
                    if (allowed is not null && !allowed.Contains(hit.Action)) { continue; }
                    var w = (double)hit.Similarity * hit.Similarity;
                    var cur = actionScores.GetValueOrDefault(hit.Action);
                    actionScores[hit.Action] = (cur.WeightedSum + (hit.OutcomeScore * w), cur.WeightSum + w, MathF.Max(cur.MaxSim, hit.Similarity));
                }

                foreach (var (action, agg) in actionScores)
                {
                    var meanOutcome = agg.WeightSum > 0.0 ? agg.WeightedSum / agg.WeightSum : 0.0;
                    var combined = Math.Clamp((0.5 * agg.MaxSim) + (0.5 * meanOutcome), 0.0, 1.0);
                    if (combined > bestScore) { bestScore = combined; bestAction = action; }
                }

                if (bestAction is not null && bestScore >= 0.55)
                {
                    return new LocalEvalOutcome(domain, true, bestAction, bestScore, "outcome-store", head?.IsCalibrated ?? false);
                }
            }
        }

        return new LocalEvalOutcome(domain, false, null, 0.0, null, head?.IsCalibrated ?? false);
    }

    public (List<CompiledDecisionHeadDto> Candidates, int MaxCompiledVersion) SelectBatchCandidates(
        DecisionGateState state,
        string? vectorRepresentation,
        bool includeEngineeringDomains)
    {
        EnsureCachesUpToDate(state);
        var personal = state.Heads ?? [];
        var activeSkillHeads = (state.SkillHeads ?? [])
            .Where(static s => !s.Inhibited)
            .Select(static s => string.IsNullOrWhiteSpace(s.Head.OwnerSkillId) ? s.Head with { OwnerSkillId = s.SkillId } : s.Head)
            .ToArray();
        var allHeads = activeSkillHeads.Length == 0 ? personal : [.. personal, .. activeSkillHeads];

        var maxCompiledVersion = 0;
        var seenDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidateHeads = new List<CompiledDecisionHeadDto>(allHeads.Length);

        foreach (var h in allHeads.OrderByDescending(static x => x.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase)))
        {
            var compiledIdx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (compiledIdx >= 0 && int.TryParse(h.HeadId[(compiledIdx + ":compiled:v".Length)..], out var v) && v > maxCompiledVersion)
            { maxCompiledVersion = v; }
            if (string.IsNullOrWhiteSpace(h.Domain) || !seenDomains.Add(h.Domain)) { continue; }
            if (!includeEngineeringDomains && h.Domain.StartsWith("swe.", StringComparison.OrdinalIgnoreCase)) { continue; }
            var sameRep = string.IsNullOrWhiteSpace(h.Representation)
                || string.Equals(h.Representation, vectorRepresentation, StringComparison.Ordinal)
                || string.Equals(h.Representation, DefaultRepresentation, StringComparison.Ordinal);
            if (sameRep) { candidateHeads.Add(h); }
        }

        return (candidateHeads, maxCompiledVersion);
    }

    public async Task<(DecisionGateState NextState, string Domain, bool ShouldAutoCompile, int NextSinceCompile, int CurrentCompileVersion, string? ActiveHeadId)> PrepareOutcomeAsync(
        DecisionGateState state,
        DecisionOutcome outcome,
        CancellationToken ct)
    {
        var domain = CanonicalizeOutcomeDomain(outcome.Domain, state.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(state.SkillHeads ?? [], domain, outcome.Action);
        var hasVec = outcome.FeatureVector is { Length: > 0 };
        var existing = state.Outcomes ?? [];
        var existingDomainOutcome = existing.LastOrDefault(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var expectedRep = existingDomainOutcome?.Representation
            ?? matchingSkills.FirstOrDefault()?.Head.Representation
            ?? (string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? null : outcome.VectorRepresentation.Trim());

        float[] vector;
        string representation;
        if (hasVec)
        {
            vector = NormalizeCopy(outcome.FeatureVector!);
            representation = !string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? outcome.VectorRepresentation.Trim() : $"vec-{vector.Length}";
        }
        else if (string.Equals(expectedRep, EntityPerceptionService.CodeStackRepresentation, StringComparison.Ordinal))
        {
            var percept = await _perception.InspectCodeTaskAsync(string.Empty, outcome.ContextText ?? string.Empty, ct).ConfigureAwait(true);
            vector = NormalizeCopy(percept.Vector);
            representation = EntityPerceptionService.CodeStackRepresentation;
        }
        else if (string.Equals(expectedRep, EntityPerceptionService.ImageSpectralRepresentation, StringComparison.Ordinal))
        {
            var percept = await _perception.InspectImageAsync(outcome.ContextText ?? string.Empty, ct).ConfigureAwait(true);
            vector = NormalizeCopy(percept.Vector);
            representation = EntityPerceptionService.ImageSpectralRepresentation;
        }
        else
        {
            vector = HybridMemoryEmbedder.LocalDeterministicEmbed(outcome.ContextText ?? string.Empty);
            representation = !string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? outcome.VectorRepresentation.Trim() : DefaultRepresentation;
        }

        if (existingDomainOutcome is not null
            && (existingDomainOutcome.Vector.Length != vector.Length
                || (!string.IsNullOrWhiteSpace(outcome.VectorRepresentation)
                    && !string.Equals(existingDomainOutcome.Representation, representation, StringComparison.Ordinal))))
        {
            throw new InvalidOperationException(
                $"VectorTag mismatch recording outcome for domain '{domain}': expected ({existingDomainOutcome.Representation}, dim={existingDomainOutcome.Vector.Length}), got ({representation}, dim={vector.Length}).");
        }

        var record = new DecisionOutcomeRecord(
            Domain: domain,
            ContextText: outcome.ContextText ?? string.Empty,
            Action: outcome.Action.Trim(),
            OutcomeScore: Math.Clamp(outcome.OutcomeScore, -1.0, 1.0),
            Vector: vector,
            Representation: representation,
            RecordedAtUnixMs: clock.GetUtcNow().ToUnixTimeMilliseconds());

        var updatedOutcomes = existing.Length >= MaxStoredOutcomes
            ? [.. existing.Skip(existing.Length - MaxStoredOutcomes + 1), record]
            : (DecisionOutcomeRecord[])[.. existing, record];

        var counters = (state.DomainCounts ?? []).ToList();
        var counterIdx = counters.FindIndex(c => string.Equals(c.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var prevCounter = counterIdx >= 0 ? counters[counterIdx] : new DomainRecompileCounter(domain, 0);
        var nextSinceCompile = prevCounter.OutcomesSinceCompile + 1;
        var currentCompileVersion = prevCounter.CompileCount;
        var updatedCounter = prevCounter with { Domain = domain, OutcomesSinceCompile = nextSinceCompile };
        if (counterIdx >= 0) { counters[counterIdx] = updatedCounter; } else { counters.Add(updatedCounter); }

        var next = state with { Version = state.Version + 1, Outcomes = updatedOutcomes, DomainCounts = [.. counters] };
        var existingHead = (next.Heads ?? []).FirstOrDefault(h => string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var domainCount = updatedOutcomes.Count(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var shouldAutoCompile = (existingHead is null && domainCount >= ColdStartAutoCompileMinOutcomes) || nextSinceCompile >= AutoRecompileInterval;
        var activeHeadId = existingHead?.HeadId ?? matchingSkills.FirstOrDefault()?.Head.HeadId;
        return (next, domain, shouldAutoCompile, nextSinceCompile, currentCompileVersion, activeHeadId);
    }

    public (DecisionGateState NextState, CompiledDecisionHeadDto Dto, string NormalizedDomain) CompileHeadState(
        DecisionGateState state,
        string domain)
    {
        var normalizedDomain = CanonicalizeOutcomeDomain(domain, state.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(state.SkillHeads ?? [], normalizedDomain, actionHint: null);
        var coveredDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalizedDomain };
        foreach (var s in matchingSkills) { if (!string.IsNullOrWhiteSpace(s.SkillDomainKey)) { coveredDomains.Add(s.SkillDomainKey); } }

        var domainOutcomes = (state.Outcomes ?? []).Where(o => coveredDomains.Contains(o.Domain) && o.Vector.Length > 0).ToArray();
        if (domainOutcomes.Length == 0 && matchingSkills.Length == 0)
        {
            throw new InvalidOperationException($"No recorded outcomes exist for domain '{normalizedDomain}' to compile a decision head.");
        }

        var refRep = domainOutcomes.Length > 0 ? domainOutcomes[^1].Representation : matchingSkills[0].Head.Representation;
        var refDim = domainOutcomes.Length > 0 ? domainOutcomes[^1].Vector.Length : matchingSkills[0].Head.Dimensions;
        var compatibleOutcomes = domainOutcomes.Where(o => o.Vector.Length == refDim && string.Equals(o.Representation, refRep, StringComparison.Ordinal)).ToArray();

        var tag = new VectorTag(
            Encoder: string.Equals(refRep, DefaultRepresentation, StringComparison.Ordinal) ? DefaultEncoder : refRep,
            ReaderRevision: CurrentReaderRevision,
            Representation: refRep,
            Dimensions: refDim,
            Fields: ["context"]);

        var positiveOutcomes = compatibleOutcomes.Where(static o => o.OutcomeScore > 0.0).ToArray();
        var negativeOutcomes = compatibleOutcomes.Where(static o => o.OutcomeScore < 0.0).ToArray();
        var caseList = new List<DecisionTrainingCase>((compatibleOutcomes.Length * 2) + 24);
        var positiveCaseList = new List<DecisionTrainingCase>(positiveOutcomes.Length + 16);
        foreach (var o in positiveOutcomes) { positiveCaseList.Add(new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag)); }

        foreach (var skill in matchingSkills)
        {
            if (skill.Head.Dimensions != refDim
                || !string.Equals(skill.Head.Representation, refRep, StringComparison.Ordinal)
                || skill.PrototypeActions.Length == 0
                || skill.PrototypeVectors.Length != skill.PrototypeActions.Length * refDim)
            { continue; }

            for (var i = 0; i < skill.PrototypeActions.Length; i++)
            {
                var action = skill.PrototypeActions[i];
                if (string.IsNullOrWhiteSpace(action)) { continue; }
                var vec = skill.PrototypeVectors.AsSpan(i * refDim, refDim).ToArray();
                SimdOutcomeSlab.NormalizeInPlace(vec);
                var suppressed = false;
                for (var n = 0; n < negativeOutcomes.Length; n++)
                {
                    var neg = negativeOutcomes[n];
                    if (string.Equals(neg.Action, action, StringComparison.OrdinalIgnoreCase) && SimdOutcomeSlab.Dot(vec, neg.Vector) > 0.65f)
                    { suppressed = true; break; }
                }
                if (!suppressed) { positiveCaseList.Add(new DecisionTrainingCase(action, vec, 1.0, tag)); }
            }
        }

        if (positiveCaseList.Count > 0) { caseList.AddRange(positiveCaseList); }
        else { foreach (var o in compatibleOutcomes) { caseList.Add(new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag)); } }

        if (caseList.Count == 0)
        {
            throw new InvalidOperationException($"No compatible training cases exist for domain '{normalizedDomain}' ({refRep}, dim={refDim}).");
        }

        var distinctActions = caseList.Select(static c => c.Action).Distinct(StringComparer.Ordinal).Count();
        var kind = caseList.Count >= 16 && distinctActions >= 2 ? HeadKind.Rank16BilinearAwr : HeadKind.CosineAbstention;
        var abstentionThreshold = kind == HeadKind.CosineAbstention ? (refDim <= 64 ? 0.50f : 0.25f) : 0.55f;

        if (matchingSkills.Length > 0 && kind == HeadKind.CosineAbstention && positiveCaseList.Count > 0 && caseList.Count < 24)
        {
            var baseCases = caseList.ToArray();
            caseList.AddRange(baseCases);
            caseList.AddRange(baseCases);
        }

        var prevCounter = (state.DomainCounts ?? []).FirstOrDefault(c => string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase));
        var nextCompileVersion = (prevCounter?.CompileCount ?? 0) + 1;
        var compiled = VennHeadCompiler.Compile($"{normalizedDomain}:compiled:v{nextCompileVersion}", normalizedDomain, kind, tag, caseList, abstentionThreshold);
        var matchingSkillId = (state.SkillHeads ?? []).FirstOrDefault(s =>
            string.Equals(s.SkillId, normalizedDomain, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.SkillDomainKey, normalizedDomain, StringComparison.OrdinalIgnoreCase))?.SkillId;
        var dto = ToDto(compiled) with { OwnerSkillId = matchingSkillId };

        var heads = (state.Heads ?? []).Where(h => !string.Equals(h.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)).Append(dto).ToArray();
        var counters = (state.DomainCounts ?? []).Where(c => !string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)).Append(new DomainRecompileCounter(normalizedDomain, 0) { CompileCount = nextCompileVersion }).ToArray();
        var next = state with { Version = state.Version + 1, Heads = heads, DomainCounts = counters };
        return (next, dto, normalizedDomain);
    }

    public void EnsureCachesUpToDate(DecisionGateState state)
    {
        if (_cacheVersion == state.Version) { return; }
        _compiledCache.Clear();
        _outcomeSlabs.Clear();
        _centroidSlabs.Clear();
        _centroidOodFloors.Clear();
        _skillOverlaysByDomain.Clear();
        _domainToSkillIds.Clear();

        foreach (var dto in state.Heads ?? []) { _compiledCache[dto.Domain] = FromDto(dto); }
        foreach (var skillEntry in state.SkillHeads ?? [])
        {
            if (skillEntry.Inhibited) { continue; }
            var compiledHead = FromDto(skillEntry.Head);
            var (centroidSlab, oodFloor) = BuildSkillPrototypeOverlay(compiledHead, skillEntry.PrototypeVectors, skillEntry.PrototypeActions);
            var overlay = new CompiledSkillOverlay(skillEntry.SkillId, compiledHead, centroidSlab, oodFloor);
            _skillOverlaysByDomain.GetOrAdd(skillEntry.SkillDomainKey, static _ => []).Add(overlay);
            if (!string.IsNullOrWhiteSpace(skillEntry.SkillId))
            {
                _domainToSkillIds.GetOrAdd(skillEntry.SkillDomainKey, static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(skillEntry.SkillId);
                if (!string.Equals(skillEntry.SkillId, skillEntry.SkillDomainKey, StringComparison.OrdinalIgnoreCase))
                { _skillOverlaysByDomain.GetOrAdd(skillEntry.SkillId, static _ => []).Add(overlay); }
            }
        }

        foreach (var group in (state.Outcomes ?? []).GroupBy(static o => o.Domain, StringComparer.Ordinal))
        {
            RebuildDomainSlabs(group.Key, [.. group]);
        }

        foreach (var (headDomain, compiledHead) in _compiledCache)
        {
            MergeSkillOverlayCentroids(headDomain, compiledHead);
        }

        _cacheVersion = state.Version;
    }

    public void InvalidateCaches() => _cacheVersion = -1;

    public void InvalidateDomainCache(string domain, DecisionGateState state)
    {
        if (_cacheVersion < 0) { return; }
        var headDto = (state.Heads ?? []).FirstOrDefault(h => string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase));
        if (headDto is not null) { _compiledCache[headDto.Domain] = FromDto(headDto); } else { _compiledCache.TryRemove(domain, out _); }

        _outcomeSlabs.TryRemove(domain, out _);
        _centroidSlabs.TryRemove(domain, out _);
        _centroidOodFloors.TryRemove(domain, out _);

        var items = (state.Outcomes ?? []).Where(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase)).ToArray();
        RebuildDomainSlabs(domain, items);
        if (_compiledCache.TryGetValue(domain, out var compiledHead))
        {
            MergeSkillOverlayCentroids(domain, compiledHead);
        }

        _cacheVersion = state.Version;
    }

    private void RebuildDomainSlabs(string domain, DecisionOutcomeRecord[] items)
    {
        if (items.Length == 0 || items[^1].Vector.Length == 0) { return; }
        var latest = items[^1];
        var tag = new VectorTag(
            Encoder: string.Equals(latest.Representation, DefaultRepresentation, StringComparison.Ordinal) ? DefaultEncoder : latest.Representation,
            ReaderRevision: CurrentReaderRevision,
            Representation: latest.Representation,
            Dimensions: latest.Vector.Length,
            Fields: ["context"]);

        var slab = new SimdOutcomeSlab(tag, Math.Max(8, items.Length));
        var compatibleItems = new List<DecisionOutcomeRecord>(items.Length);
        foreach (var item in items)
        {
            if (item.Vector.Length == tag.Dimensions && string.Equals(item.Representation, tag.Representation, StringComparison.Ordinal))
            {
                slab.Add(item.Vector, item.Action, item.OutcomeScore, tag);
                compatibleItems.Add(item);
            }
        }
        _outcomeSlabs[domain] = slab;

        var positiveItems = compatibleItems.Where(static i => i.OutcomeScore > 0.0).ToList();
        if (positiveItems.Count == 0) { return; }
        var actionGroups = positiveItems.GroupBy(static i => i.Action, StringComparer.Ordinal).ToArray();
        var centroidSlab = new SimdOutcomeSlab(tag, Math.Max(4, actionGroups.Length));
        foreach (var ag in actionGroups)
        {
            var centroid = new float[tag.Dimensions];
            foreach (var row in ag) { for (var d = 0; d < tag.Dimensions; d++) { centroid[d] += row.Vector[d]; } }
            SimdOutcomeSlab.NormalizeInPlace(centroid);
            centroidSlab.Add(centroid, ag.Key, 1.0, tag);
        }
        _centroidSlabs[domain] = centroidSlab;

        var minTrainSim = float.MaxValue;
        foreach (var row in positiveItems)
        {
            var hits = centroidSlab.ScoreTopK(row.Vector, topK: 1);
            if (hits.Length > 0 && hits[0].Similarity < minTrainSim) { minTrainSim = hits[0].Similarity; }
        }
        if (minTrainSim < float.MaxValue)
        {
            var baseFloor = tag.Dimensions <= 64 ? 0.50f : 0.16f;
            _centroidOodFloors[domain] = Math.Clamp(MathF.Max(baseFloor, minTrainSim * 0.55f), 0.12f, 0.72f);
        }
    }

    private void MergeSkillOverlayCentroids(string headDomain, CompiledDecisionHead compiledHead)
    {
        if (!_skillOverlaysByDomain.TryGetValue(headDomain, out var skillOverlays) || skillOverlays.Count == 0) { return; }
        var d = compiledHead.Tag.Dimensions;
        var mergedSlab = new SimdOutcomeSlab(compiledHead.Tag, Math.Max(8, skillOverlays.Count * 6 + 4));
        if (_centroidSlabs.TryGetValue(headDomain, out var existingSlab) && existingSlab.Dimensions == d)
        {
            for (var r = 0; r < existingSlab.Count; r++) { mergedSlab.Add(existingSlab.GetRow(r), existingSlab.GetAction(r), 1.0, compiledHead.Tag); }
        }

        var minSkillFloor = _centroidOodFloors.TryGetValue(headDomain, out var existingFloor) ? existingFloor : (d <= 64 ? 0.50f : 0.16f);
        foreach (var ov in skillOverlays)
        {
            if (ov.CentroidSlab is { Count: > 0 } s && s.Dimensions == d)
            {
                for (var r = 0; r < s.Count; r++) { mergedSlab.Add(s.GetRow(r), s.GetAction(r), 1.0, compiledHead.Tag); }
                minSkillFloor = Math.Min(minSkillFloor, ov.OodFloor);
            }
        }
        if (mergedSlab.Count > 0) { _centroidSlabs[headDomain] = mergedSlab; _centroidOodFloors[headDomain] = minSkillFloor; }
    }

    private bool TryResolvePersonalHead(string domain, int expectedDimensions, string? explicitRepresentation, out CompiledDecisionHead head, out string headCacheDomain)
    {
        if (_compiledCache.TryGetValue(domain, out var direct)) { head = direct; headCacheDomain = domain; return true; }
        if (_domainToSkillIds.TryGetValue(domain, out var skillIds))
        {
            var repTrim = string.IsNullOrWhiteSpace(explicitRepresentation) ? null : explicitRepresentation.Trim();
            foreach (var skillId in skillIds)
            {
                if (_compiledCache.TryGetValue(skillId, out var skillHead)
                    && skillHead.Tag.Dimensions == expectedDimensions
                    && (repTrim is null || string.Equals(skillHead.Tag.Representation, repTrim, StringComparison.Ordinal)))
                { head = skillHead; headCacheDomain = skillId; return true; }
            }
        }
        head = null!;
        headCacheDomain = domain;
        return false;
    }

    private static (SimdOutcomeSlab? CentroidSlab, float OodFloor) BuildSkillPrototypeOverlay(CompiledDecisionHead head, float[] prototypeVectors, string[] prototypeActions)
    {
        var d = head.Tag.Dimensions;
        if (d <= 0 || prototypeActions.Length == 0 || prototypeVectors.Length != prototypeActions.Length * d)
        { return (null, head.Tag.Dimensions <= 64 ? 0.50f : 0.16f); }

        var grouped = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < prototypeActions.Length; i++)
        {
            var action = prototypeActions[i];
            if (string.IsNullOrWhiteSpace(action)) { continue; }
            if (!grouped.TryGetValue(action, out var list)) { list = []; grouped[action] = list; }
            list.Add(i);
        }
        if (grouped.Count == 0) { return (null, head.Tag.Dimensions <= 64 ? 0.50f : 0.16f); }

        var centroidSlab = new SimdOutcomeSlab(head.Tag, Math.Max(4, grouped.Count));
        foreach (var (action, indices) in grouped)
        {
            var centroid = new float[d];
            foreach (var rowIdx in indices)
            {
                var row = prototypeVectors.AsSpan(rowIdx * d, d);
                for (var j = 0; j < d; j++) { centroid[j] += row[j]; }
            }
            SimdOutcomeSlab.NormalizeInPlace(centroid);
            centroidSlab.Add(centroid, action, 1.0, head.Tag);
        }

        var baseFloor = d <= 64 ? 0.45f : 0.14f;
        if (prototypeActions.Length <= grouped.Count) { return (centroidSlab, baseFloor); }
        var minProtoSim = float.MaxValue;
        foreach (var (_, indices) in grouped)
        {
            if (indices.Count <= 1) { continue; }
            foreach (var i in indices)
            {
                var hits = centroidSlab.ScoreTopK(prototypeVectors.AsSpan(i * d, d), topK: 1);
                if (hits.Length > 0 && hits[0].Similarity < minProtoSim) { minProtoSim = hits[0].Similarity; }
            }
        }
        var oodFloor = minProtoSim < float.MaxValue ? Math.Clamp(MathF.Max(baseFloor, minProtoSim * 0.55f), 0.12f, 0.72f) : baseFloor;
        return (centroidSlab, oodFloor);
    }

    internal static string NormalizeDomain(string domain) => domain.Trim();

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
        var skillAliasMatch = skillHeads.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.SkillId) && string.Equals(NormalizeSkillAlias(s.SkillId), cleanAlias, StringComparison.OrdinalIgnoreCase));
        if (skillAliasMatch is not null) { return skillAliasMatch.SkillId; }
        foreach (var s in skillHeads)
        {
            if (string.Equals(s.SkillDomainKey, clean, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Head.Domain, clean, StringComparison.OrdinalIgnoreCase))
            { return clean; }
        }
        return clean;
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

    private static float[] NormalizeCopy(float[] vector)
    {
        var copy = (float[])vector.Clone();
        SimdOutcomeSlab.NormalizeInPlace(copy);
        return copy;
    }

    private static CompiledDecisionHeadDto ToDto(CompiledDecisionHead head) => new(
        HeadId: head.HeadId, Domain: head.Domain, HeadKind: head.Kind.ToString(),
        VectorTagProfile: head.Tag.Encoder, ReaderRevision: head.Tag.ReaderRevision,
        Representation: head.Tag.Representation, Dimensions: head.Tag.Dimensions,
        Actions: head.Actions, Weights: head.Weights, Biases: head.Biases,
        Temperature: head.Temperature, AbstentionThreshold: head.AbstentionThreshold,
        ReportEce: head.ReportEce, IsCalibrated: head.IsCalibrated, WeightsSha256: head.WeightsSha256);

    private static CompiledDecisionHead FromDto(CompiledDecisionHeadDto dto)
    {
        var kind = Enum.TryParse<HeadKind>(dto.HeadKind, ignoreCase: true, out var parsed) ? parsed : HeadKind.CosineAbstention;
        var tag = new VectorTag(Encoder: dto.VectorTagProfile, ReaderRevision: Math.Max(1, dto.ReaderRevision), Representation: dto.Representation, Dimensions: Math.Max(1, dto.Dimensions), Fields: ["context"]);
        return new CompiledDecisionHead(dto.HeadId, dto.Domain, kind, tag, dto.Actions ?? [], dto.Weights ?? [], dto.Biases ?? [], dto.Temperature, dto.AbstentionThreshold, dto.ReportEce, dto.IsCalibrated, dto.WeightsSha256);
    }
}
