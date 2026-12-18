using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Decisions;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.SystemOne;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Decisions;

[GenerateSerializer, Alias("ai.decision.outcome-record")]
internal sealed record DecisionOutcomeRecord(
    [property: Id(0)] string Domain,
    [property: Id(1)] string ContextText,
    [property: Id(2)] string Action,
    [property: Id(3)] double OutcomeScore,
    [property: Id(4)] float[] Vector,
    [property: Id(5)] string Representation,
    [property: Id(6)] long RecordedAtUnixMs)
{
    public DecisionOutcomeRecord() : this("", "", "", 0d, [], "", 0L) { }
}

[GenerateSerializer, Alias("ai.decision.domain-counter")]
internal sealed record DomainRecompileCounter(
    [property: Id(0)] string Domain,
    [property: Id(1)] int OutcomesSinceCompile)
{
    public DomainRecompileCounter() : this("", 0) { }

    [Id(2)] public int CompileCount { get; init; }
}

[GenerateSerializer, Alias("ai.decision.skill-mounted-head")]
internal sealed record SkillMountedHead(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string SkillDomainKey,
    [property: Id(2)] CompiledDecisionHeadDto Head,
    [property: Id(3)] bool Inhibited,
    [property: Id(4)] float[] PrototypeVectors,
    [property: Id(5)] string[] PrototypeActions)
{
    public SkillMountedHead() : this("", "", new CompiledDecisionHeadDto(), false, [], []) { }
}

[Signal("ai.decision.gate-journaled")]
internal sealed record DecisionGateJournaled(
    string Domain,
    int Version,
    string Operation) : Signal;

[GenerateSerializer, Alias("ai.decision.gate-state")]
internal sealed record DecisionGateState
{
    [Id(0)] public int Version { get; init; }
    [Id(1)] public CompiledDecisionHeadDto[] Heads { get; init; } = [];
    [Id(2)] public DecisionOutcomeRecord[] Outcomes { get; init; } = [];
    [Id(3)] public DomainRecompileCounter[] DomainCounts { get; init; } = [];
    [Id(4)] public SkillMountedHead[] SkillHeads { get; init; } = [];
}

/// <summary>
/// Unified System-1 Decision Gate (<c>[Neuron("ai.decision-gate")]</c>):
/// <list type="number">
///   <item>Sub-millisecond SIMD <see cref="CompiledDecisionHead"/> evaluation (<c>Source: "venn-head"</c>).</item>
///   <item>Contiguous <see cref="SimdOutcomeSlab"/> outcome-store lookup (<c>Source: "outcome-store"</c>).</item>
///   <item><see cref="ISystemOne"/> (Jev / local System-2) escalation on abstention with auto-recorded <see cref="DecisionOutcome"/> and threshold head recompilation.</item>
/// </list>
/// </summary>
[Neuron("ai.decision-gate")]
internal sealed class DecisionGateNeuron(
    HttpSystemOne? httpSystemOne = null,
    IServiceProvider? services = null,
    EdgeAuthority? edgeAuthority = null,
    TimeProvider? clock = null,
    ILogger<DecisionGateNeuron>? logger = null) : Neuron<DecisionGateState>, IDecisionGate
{
    private const int MaxStoredOutcomes = 4096;
    private const int AutoRecompileInterval = 8;
    private const int ColdStartAutoCompileMinOutcomes = 3;
    private const int CurrentReaderRevision = 1;
    private const string DefaultEncoder = "deterministic-384";
    private const string DefaultRepresentation = "aligned-384";

    private sealed record CompiledSkillOverlay(
        string SkillId,
        CompiledDecisionHead Head,
        SimdOutcomeSlab? CentroidSlab,
        float OodFloor);

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DecisionGateNeuron>.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly EntityPerceptionService _perception = new();
    private readonly ConcurrentDictionary<string, CompiledDecisionHead> _compiledCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SimdOutcomeSlab> _outcomeSlabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SimdOutcomeSlab> _centroidSlabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, float> _centroidOodFloors = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, List<CompiledSkillOverlay>> _skillOverlaysByDomain = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HashSet<string>> _domainToSkillIds = new(StringComparer.OrdinalIgnoreCase);
    private int _cacheVersion = -1;

    [On]
    public Task On(DecisionStimulus stimulus)
        => EvaluateAsync(stimulus, CancellationToken.None);

    [On]
    public Task On(DecisionOutcome outcome)
        => RecordOutcomeAsync(outcome, CancellationToken.None);

    public async Task<DecisionGateResult> EvaluateAsync(
        DecisionStimulus stimulus,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        ArgumentException.ThrowIfNullOrWhiteSpace(stimulus.Domain);

        var sw = Stopwatch.StartNew();
        var domain = CanonicalizeOutcomeDomain(stimulus.Domain, State.SkillHeads ?? []);
        EnsureCachesUpToDate();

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

        // 1. Fast path: compiled personal Venn decision head (< 0.5 ms), including owning-skill personal heads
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
                    if (oodHits.Length == 0 || oodHits[0].Similarity < oodFloor)
                    {
                        passesOod = false;
                    }
                }

                if (passesOod)
                {
                    var headEval = head.Evaluate(featureVec, candidateActions: stimulus.CandidateActions);
                    if (!headEval.Abstained && !string.IsNullOrWhiteSpace(headEval.ChosenAction))
                    {
                        sw.Stop();
                        var elapsed = sw.Elapsed.TotalMilliseconds;
                        await Publish(new DecisionMade(domain, headEval.ChosenAction, headEval.Confidence, "venn-head", elapsed));
                        return new DecisionGateResult(
                            Abstained: false,
                            ChosenAction: headEval.ChosenAction,
                            Confidence: headEval.Confidence,
                            Source: "venn-head",
                            ElapsedMs: elapsed,
                            IsCalibrated: head.IsCalibrated);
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
                if (hasExplicitVector)
                {
                    if (!string.IsNullOrWhiteSpace(stimulus.VectorRepresentation)
                        && !string.Equals(overlayHead.Tag.Representation, stimulus.VectorRepresentation.Trim(), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (featureVec.Length != overlayHead.Tag.Dimensions)
                    {
                        continue;
                    }
                }

                if (featureVec.Length != overlayHead.Tag.Dimensions)
                {
                    continue;
                }

                if (overlay.CentroidSlab is { Count: > 0 } cSlab && cSlab.Dimensions == featureVec.Length)
                {
                    var oodHits = cSlab.ScoreTopK(featureVec, topK: 1);
                    if (oodHits.Length == 0 || oodHits[0].Similarity < overlay.OodFloor)
                    {
                        continue;
                    }
                }

                var eval = overlayHead.Evaluate(featureVec, candidateActions: stimulus.CandidateActions);
                if (!eval.Abstained
                    && !string.IsNullOrWhiteSpace(eval.ChosenAction)
                    && (bestOverlayEval is null || eval.Confidence > bestOverlayEval.Confidence))
                {
                    bestOverlayEval = eval;
                    bestOverlay = overlay;
                }
            }

            if (bestOverlayEval is not null && bestOverlay is not null && !string.IsNullOrWhiteSpace(bestOverlayEval.ChosenAction))
            {
                sw.Stop();
                var elapsed = sw.Elapsed.TotalMilliseconds;
                await Publish(new DecisionMade(domain, bestOverlayEval.ChosenAction, bestOverlayEval.Confidence, "venn-head", elapsed));
                return new DecisionGateResult(
                    Abstained: false,
                    ChosenAction: bestOverlayEval.ChosenAction,
                    Confidence: bestOverlayEval.Confidence,
                    Source: "venn-head",
                    ElapsedMs: elapsed,
                    IsCalibrated: bestOverlay.Head.IsCalibrated);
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
                var minCos = _centroidOodFloors.TryGetValue(domain, out var floor)
                    ? MathF.Max(baseMinCos, floor)
                    : baseMinCos;
                var hits = slab.ScoreTopK(featureVec, topK: 8);
                var allowed = stimulus.CandidateActions is { Length: > 0 }
                    ? stimulus.CandidateActions.ToHashSet(StringComparer.Ordinal)
                    : null;

                var bestScore = 0.0;
                string? bestAction = null;
                var actionScores = new Dictionary<string, (double WeightedSum, double WeightSum, float MaxSim)>(StringComparer.Ordinal);

                foreach (var hit in hits)
                {
                    if (hit.Similarity < minCos || hit.OutcomeScore <= 0.0)
                    {
                        continue;
                    }

                    if (allowed is not null && !allowed.Contains(hit.Action))
                    {
                        continue;
                    }

                    var w = (double)hit.Similarity * hit.Similarity;
                    var cur = actionScores.GetValueOrDefault(hit.Action);
                    actionScores[hit.Action] = (
                        cur.WeightedSum + (hit.OutcomeScore * w),
                        cur.WeightSum + w,
                        MathF.Max(cur.MaxSim, hit.Similarity));
                }

                foreach (var (action, agg) in actionScores)
                {
                    var meanOutcome = agg.WeightSum > 0.0 ? agg.WeightedSum / agg.WeightSum : 0.0;
                    var combined = Math.Clamp((0.5 * agg.MaxSim) + (0.5 * meanOutcome), 0.0, 1.0);
                    if (combined > bestScore)
                    {
                        bestScore = combined;
                        bestAction = action;
                    }
                }

                if (bestAction is not null && bestScore >= 0.55)
                {
                    sw.Stop();
                    var elapsed = sw.Elapsed.TotalMilliseconds;
                    await Publish(new DecisionMade(domain, bestAction, bestScore, "outcome-store", elapsed));
                    return new DecisionGateResult(
                        Abstained: false,
                        ChosenAction: bestAction,
                        Confidence: bestScore,
                        Source: "outcome-store",
                        ElapsedMs: elapsed,
                        IsCalibrated: head?.IsCalibrated ?? false);
                }
            }
        }

        // 3. Escalate to Jev (HttpSystemOne / LocalSystemOneEscalator / ISystemOne) on abstention
        // Only when explicitly requested (AllowEscalation == true); passive pre-turn head scanning never escalates.
        // EvaluateAsync is [ReadOnlyCall] and must remain strictly side-effect-free (no RecordOutcomeAsync / Save).
        if (stimulus.AllowEscalation
            && stimulus.CandidateActions is { Length: > 0 }
            && !string.IsNullOrWhiteSpace(stimulus.ContextText))
        {
            var escalated = await TryEscalateToJevAsync(domain, stimulus, ct).ConfigureAwait(true);
            if (escalated is { ChosenAction: { } chosenAction, Confidence: >= 0.50 })
            {
                var confidence = escalated.Value.Confidence;
                sw.Stop();
                var elapsed = sw.Elapsed.TotalMilliseconds;
                await Publish(new DecisionMade(domain, chosenAction, confidence, "jev-escalation", elapsed));
                return new DecisionGateResult(
                    Abstained: false,
                    ChosenAction: chosenAction,
                    Confidence: confidence,
                    Source: "jev-escalation",
                    ElapsedMs: elapsed,
                    IsCalibrated: head?.IsCalibrated ?? false);
            }
        }

        sw.Stop();
        var abstainedMs = sw.Elapsed.TotalMilliseconds;
        await Publish(new DecisionAbstained(domain, "No calibrated head or outcome precedent exceeded threshold.", 0.0));
        return new DecisionGateResult(
            Abstained: true,
            ChosenAction: null,
            Confidence: 0.0,
            Source: "abstain",
            ElapsedMs: abstainedMs,
            IsCalibrated: head?.IsCalibrated ?? false);
    }

    public async Task<DecisionBatchResult> EvaluateBatchAsync(
        string contextText,
        float[]? featureVector = null,
        string? vectorRepresentation = null,
        bool includeEngineeringDomains = true,
        bool allowEscalation = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        EnsureCachesUpToDate();

        var personal = State.Heads ?? [];
        var activeSkillHeads = (State.SkillHeads ?? [])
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
            if (compiledIdx >= 0
                && int.TryParse(h.HeadId[(compiledIdx + ":compiled:v".Length)..], out var v)
                && v > maxCompiledVersion)
            {
                maxCompiledVersion = v;
            }

            if (string.IsNullOrWhiteSpace(h.Domain) || !seenDomains.Add(h.Domain))
            {
                continue;
            }

            if (!includeEngineeringDomains && h.Domain.StartsWith("swe.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var sameRep = string.IsNullOrWhiteSpace(h.Representation)
                || string.Equals(h.Representation, vectorRepresentation, StringComparison.Ordinal)
                || string.Equals(h.Representation, DefaultRepresentation, StringComparison.Ordinal);
            if (sameRep)
            {
                candidateHeads.Add(h);
            }
        }

        DecisionBatchMatch? bestMatch = null;
        var matches = new List<DecisionBatchMatch>();

        foreach (var h in candidateHeads)
        {
            var useFeatureVector = featureVector is { Length: > 0 }
                && string.Equals(h.Representation, vectorRepresentation, StringComparison.Ordinal)
                && (h.Dimensions <= 0 || h.Dimensions == featureVector.Length);

            var stimulus = new DecisionStimulus(
                Domain: h.Domain,
                ContextText: contextText,
                CandidateActions: h.Actions ?? [],
                FeatureVector: useFeatureVector ? featureVector : null,
                VectorRepresentation: useFeatureVector ? vectorRepresentation : null,
                AllowEscalation: allowEscalation);

            var res = await EvaluateAsync(stimulus, ct).ConfigureAwait(true);
            if (!res.Abstained && !string.IsNullOrWhiteSpace(res.ChosenAction))
            {
                var match = new DecisionBatchMatch(h, res);
                matches.Add(match);

                var isNewCompiled = h.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase);
                var isBestCompiled = bestMatch?.Head.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase) ?? false;
                if (bestMatch is null
                    || (isNewCompiled && !isBestCompiled)
                    || res.Confidence > bestMatch.Result.Confidence)
                {
                    bestMatch = match;
                }
            }
        }

        sw.Stop();
        return new DecisionBatchResult(
            BestMatch: bestMatch,
            Matches: [.. matches],
            MaxCompiledVersion: maxCompiledVersion,
            ElapsedMs: sw.Elapsed.TotalMilliseconds);
    }

    public async Task RecordOutcomeAsync(
        DecisionOutcome outcome,
        CancellationToken ct = default)
        => _ = await RecordOutcomeWithReceiptAsync(outcome, ct).ConfigureAwait(true);

    public async Task<DecisionOutcomeResult> RecordOutcomeWithReceiptAsync(
        DecisionOutcome outcome,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome.Domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome.Action);
        ct.ThrowIfCancellationRequested();

        var domain = CanonicalizeOutcomeDomain(outcome.Domain, State.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(State.SkillHeads ?? [], domain, outcome.Action);
        var hasVec = outcome.FeatureVector is { Length: > 0 };
        var existing = State.Outcomes ?? [];
        var existingDomainOutcome = existing.LastOrDefault(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var expectedRep = existingDomainOutcome?.Representation
            ?? matchingSkills.FirstOrDefault()?.Head.Representation
            ?? (string.IsNullOrWhiteSpace(outcome.VectorRepresentation) ? null : outcome.VectorRepresentation.Trim());

        float[] vector;
        string representation;
        if (hasVec)
        {
            vector = NormalizeCopy(outcome.FeatureVector!);
            representation = !string.IsNullOrWhiteSpace(outcome.VectorRepresentation)
                ? outcome.VectorRepresentation.Trim()
                : $"vec-{vector.Length}";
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
            representation = !string.IsNullOrWhiteSpace(outcome.VectorRepresentation)
                ? outcome.VectorRepresentation.Trim()
                : DefaultRepresentation;
        }

        // Enforce hard VectorTag compatibility against existing domain outcomes
        if (existingDomainOutcome is not null)
        {
            if (existingDomainOutcome.Vector.Length != vector.Length
                || (!string.IsNullOrWhiteSpace(outcome.VectorRepresentation)
                    && !string.Equals(existingDomainOutcome.Representation, representation, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    $"VectorTag mismatch recording outcome for domain '{domain}': expected ({existingDomainOutcome.Representation}, dim={existingDomainOutcome.Vector.Length}), got ({representation}, dim={vector.Length}).");
            }
        }

        var record = new DecisionOutcomeRecord(
            Domain: domain,
            ContextText: outcome.ContextText ?? string.Empty,
            Action: outcome.Action.Trim(),
            OutcomeScore: Math.Clamp(outcome.OutcomeScore, -1.0, 1.0),
            Vector: vector,
            Representation: representation,
            RecordedAtUnixMs: _clock.GetUtcNow().ToUnixTimeMilliseconds());

        var updatedOutcomes = existing.Length >= MaxStoredOutcomes
            ? [.. existing.Skip(existing.Length - MaxStoredOutcomes + 1), record]
            : (DecisionOutcomeRecord[])[.. existing, record];

        var counters = (State.DomainCounts ?? []).ToList();
        var counterIdx = counters.FindIndex(c => string.Equals(c.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var prevCounter = counterIdx >= 0 ? counters[counterIdx] : new DomainRecompileCounter(domain, 0);
        var nextSinceCompile = prevCounter.OutcomesSinceCompile + 1;
        var currentCompileVersion = prevCounter.CompileCount;
        var updatedCounter = prevCounter with { Domain = domain, OutcomesSinceCompile = nextSinceCompile };
        if (counterIdx >= 0)
        {
            counters[counterIdx] = updatedCounter;
        }
        else
        {
            counters.Add(updatedCounter);
        }

        var next = State with
        {
            Version = State.Version + 1,
            Outcomes = updatedOutcomes,
            DomainCounts = [.. counters],
        };

        await Save(next, new DecisionGateJournaled(domain, next.Version, "record-outcome"));
        InvalidateDomainCache(domain, next);

        // Auto-recompile when no personal head exists yet (after cold-start floor) or at threshold
        var existingHead = (next.Heads ?? []).FirstOrDefault(h => string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var hasPersonalHead = existingHead is not null;
        var domainCount = updatedOutcomes.Count(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase));
        var shouldAutoCompile = (!hasPersonalHead && domainCount >= ColdStartAutoCompileMinOutcomes)
            || nextSinceCompile >= AutoRecompileInterval;

        if (shouldAutoCompile)
        {
            var compiled = await CompileHeadAsync(domain, ct).ConfigureAwait(true);
            var afterCounter = (State.DomainCounts ?? []).FirstOrDefault(c => string.Equals(c.Domain, domain, StringComparison.OrdinalIgnoreCase));
            return new DecisionOutcomeResult(
                Domain: domain,
                GateVersion: State.Version,
                OutcomesSinceCompile: 0,
                TriggeredRecompile: true,
                CompiledHeadId: compiled.HeadId,
                AutoCompileVersion: afterCounter?.CompileCount ?? (currentCompileVersion + 1));
        }

        var activeHeadId = existingHead?.HeadId ?? matchingSkills.FirstOrDefault()?.Head.HeadId;
        return new DecisionOutcomeResult(
            Domain: domain,
            GateVersion: State.Version,
            OutcomesSinceCompile: nextSinceCompile,
            TriggeredRecompile: false,
            CompiledHeadId: activeHeadId,
            AutoCompileVersion: currentCompileVersion);
    }

    public async Task<CompiledDecisionHeadDto> CompileHeadAsync(
        string domain,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ct.ThrowIfCancellationRequested();

        var normalizedDomain = CanonicalizeOutcomeDomain(domain, State.SkillHeads ?? []);
        var matchingSkills = FindMatchingSkillHeads(State.SkillHeads ?? [], normalizedDomain, actionHint: null);
        var coveredDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalizedDomain };
        foreach (var s in matchingSkills)
        {
            if (!string.IsNullOrWhiteSpace(s.SkillDomainKey))
            {
                coveredDomains.Add(s.SkillDomainKey);
            }
        }

        var domainOutcomes = (State.Outcomes ?? [])
            .Where(o => coveredDomains.Contains(o.Domain) && o.Vector.Length > 0)
            .ToArray();

        if (domainOutcomes.Length == 0 && matchingSkills.Length == 0)
        {
            throw new InvalidOperationException($"No recorded outcomes exist for domain '{normalizedDomain}' to compile a decision head.");
        }

        var refRep = domainOutcomes.Length > 0
            ? domainOutcomes[^1].Representation
            : matchingSkills[0].Head.Representation;
        var refDim = domainOutcomes.Length > 0
            ? domainOutcomes[^1].Vector.Length
            : matchingSkills[0].Head.Dimensions;
        var compatibleOutcomes = domainOutcomes
            .Where(o => o.Vector.Length == refDim && string.Equals(o.Representation, refRep, StringComparison.Ordinal))
            .ToArray();

        var tag = new VectorTag(
            Encoder: string.Equals(refRep, DefaultRepresentation, StringComparison.Ordinal) ? DefaultEncoder : refRep,
            ReaderRevision: CurrentReaderRevision,
            Representation: refRep,
            Dimensions: refDim,
            Fields: ["context"]);

        var positiveOutcomes = compatibleOutcomes.Where(static o => o.OutcomeScore > 0.0).ToArray();
        var negativeOutcomes = compatibleOutcomes.Where(static o => o.OutcomeScore < 0.0).ToArray();

        // VennHeadCompiler calibrates temperature & report ECE assuming every case's Action is the target class,
        // so pass positive-outcome cases + non-conflicting skill prototypes to compilation while using
        // negative outcomes to suppress conflicting prototypes.
        var caseList = new List<DecisionTrainingCase>((compatibleOutcomes.Length * 2) + 24);
        var positiveCaseList = new List<DecisionTrainingCase>(positiveOutcomes.Length + 16);
        foreach (var o in positiveOutcomes)
        {
            positiveCaseList.Add(new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag));
        }

        // Seed initial prototype cases from matching mounted skill overlay heads so skill-backed domains
        // retain calibrated baseline action prototypes alongside closed-loop +1.0 / -1.0 feedback.
        foreach (var skill in matchingSkills)
        {
            if (skill.Head.Dimensions != refDim
                || !string.Equals(skill.Head.Representation, refRep, StringComparison.Ordinal)
                || skill.PrototypeActions.Length == 0
                || skill.PrototypeVectors.Length != skill.PrototypeActions.Length * refDim)
            {
                continue;
            }

            for (var i = 0; i < skill.PrototypeActions.Length; i++)
            {
                var action = skill.PrototypeActions[i];
                if (string.IsNullOrWhiteSpace(action))
                {
                    continue;
                }

                var vec = skill.PrototypeVectors.AsSpan(i * refDim, refDim).ToArray();
                SimdOutcomeSlab.NormalizeInPlace(vec);

                var suppressedByNegative = false;
                for (var n = 0; n < negativeOutcomes.Length; n++)
                {
                    var neg = negativeOutcomes[n];
                    if (string.Equals(neg.Action, action, StringComparison.OrdinalIgnoreCase)
                        && SimdOutcomeSlab.Dot(vec, neg.Vector) > 0.65f)
                    {
                        suppressedByNegative = true;
                        break;
                    }
                }

                if (!suppressedByNegative)
                {
                    positiveCaseList.Add(new DecisionTrainingCase(action, vec, 1.0, tag));
                }
            }
        }

        if (positiveCaseList.Count > 0)
        {
            caseList.AddRange(positiveCaseList);
        }
        else
        {
            foreach (var o in compatibleOutcomes)
            {
                caseList.Add(new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag));
            }
        }

        if (caseList.Count == 0)
        {
            throw new InvalidOperationException($"No compatible training cases exist for domain '{normalizedDomain}' ({refRep}, dim={refDim}).");
        }

        var distinctActions = caseList
            .Select(static c => c.Action)
            .Distinct(StringComparer.Ordinal)
            .Count();

        var kind = caseList.Count >= 16 && distinctActions >= 2
            ? HeadKind.Rank16BilinearAwr
            : HeadKind.CosineAbstention;
        var abstentionThreshold = kind == HeadKind.CosineAbstention
            ? (refDim <= 64 ? 0.50f : 0.25f)
            : 0.55f;

        // For skill-backed domains using CosineAbstention (< 16 base cases), replicate the balanced
        // positive/prototype set across train/selection/report chunks so all actions appear in trainIdx.
        if (matchingSkills.Length > 0 && kind == HeadKind.CosineAbstention && positiveCaseList.Count > 0 && caseList.Count < 24)
        {
            var baseCases = caseList.ToArray();
            caseList.AddRange(baseCases);
            caseList.AddRange(baseCases);
        }

        var prevCounter = (State.DomainCounts ?? []).FirstOrDefault(c => string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase));
        var nextCompileVersion = (prevCounter?.CompileCount ?? 0) + 1;

        var compiled = VennHeadCompiler.Compile(
            headId: $"{normalizedDomain}:compiled:v{nextCompileVersion}",
            domain: normalizedDomain,
            kind: kind,
            tag: tag,
            cases: caseList,
            abstentionThreshold: abstentionThreshold);

        var matchingSkillId = (State.SkillHeads ?? [])
            .FirstOrDefault(s => string.Equals(s.SkillId, normalizedDomain, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.SkillDomainKey, normalizedDomain, StringComparison.OrdinalIgnoreCase))
            ?.SkillId;
        var dto = ToDto(compiled) with { OwnerSkillId = matchingSkillId };

        var heads = (State.Heads ?? [])
            .Where(h => !string.Equals(h.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase))
            .Append(dto)
            .ToArray();

        var counters = (State.DomainCounts ?? [])
            .Where(c => !string.Equals(c.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase))
            .Append(new DomainRecompileCounter(normalizedDomain, 0) { CompileCount = nextCompileVersion })
            .ToArray();

        var next = State with
        {
            Version = State.Version + 1,
            Heads = heads,
            DomainCounts = counters,
        };

        await Save(next, new DecisionGateJournaled(normalizedDomain, next.Version, "compile-head"));
        InvalidateDomainCache(normalizedDomain, next);
        return dto;
    }

    public Task<CompiledDecisionHeadDto[]> ReadHeadsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var personal = State.Heads ?? [];
        var activeSkillHeads = (State.SkillHeads ?? [])
            .Where(static s => !s.Inhibited)
            .Select(static s => string.IsNullOrWhiteSpace(s.Head.OwnerSkillId) ? s.Head with { OwnerSkillId = s.SkillId } : s.Head)
            .ToArray();
        return Task.FromResult(activeSkillHeads.Length == 0 ? personal : [.. personal, .. activeSkillHeads]);
    }

    public async Task MountSkillHeadAsync(
        string skillId,
        CompiledDecisionHeadDto head,
        float[]? prototypeVectors = null,
        string[]? prototypeActions = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ArgumentNullException.ThrowIfNull(head);
        ArgumentException.ThrowIfNullOrWhiteSpace(head.Domain);
        ct.ThrowIfCancellationRequested();

        var cleanSkillId = skillId.Trim();
        var cleanDomain = NormalizeDomain(head.Domain);
        var normalizedHead = head with { Domain = cleanDomain, OwnerSkillId = cleanSkillId };

        var vectors = prototypeVectors is { Length: > 0 } ? (float[])prototypeVectors.Clone() : [];
        var actions = prototypeActions is { Length: > 0 } ? (string[])prototypeActions.Clone() : [];

        if (actions.Length > 0 && normalizedHead.Dimensions > 0 && vectors.Length != actions.Length * normalizedHead.Dimensions)
        {
            throw new ArgumentException(
                $"Prototype vector length ({vectors.Length}) must equal prototypeActions.Length * head.Dimensions ({actions.Length * normalizedHead.Dimensions}).",
                nameof(prototypeVectors));
        }

        var mounted = new SkillMountedHead(
            SkillId: cleanSkillId,
            SkillDomainKey: cleanDomain,
            Head: normalizedHead,
            Inhibited: false,
            PrototypeVectors: vectors,
            PrototypeActions: actions);

        var updatedSkillHeads = (State.SkillHeads ?? [])
            .Where(s => !(string.Equals(s.SkillId, cleanSkillId, StringComparison.Ordinal)
                && string.Equals(s.SkillDomainKey, cleanDomain, StringComparison.Ordinal)))
            .Append(mounted)
            .ToArray();

        var next = State with
        {
            Version = State.Version + 1,
            SkillHeads = updatedSkillHeads,
        };

        await Save(next, new DecisionGateJournaled(cleanDomain, next.Version, $"mount-skill:{cleanSkillId}"));
        InvalidateCaches();
        EnsureCachesUpToDate();
    }

    public async Task RemoveSkillHeadAsync(
        string skillId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();

        var cleanSkillId = skillId.Trim();
        var existing = State.SkillHeads ?? [];
        var remaining = existing
            .Where(s => !string.Equals(s.SkillId, cleanSkillId, StringComparison.Ordinal))
            .ToArray();

        if (remaining.Length == existing.Length)
        {
            return;
        }

        var next = State with
        {
            Version = State.Version + 1,
            SkillHeads = remaining,
        };

        await Save(next, new DecisionGateJournaled(cleanSkillId, next.Version, $"remove-skill:{cleanSkillId}"));
        InvalidateCaches();
        EnsureCachesUpToDate();
    }

    public async Task InhibitSkillHeadAsync(
        string skillId,
        bool inhibited,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();

        var cleanSkillId = skillId.Trim();
        var existing = State.SkillHeads ?? [];
        var changed = false;
        var updated = new SkillMountedHead[existing.Length];
        for (var i = 0; i < existing.Length; i++)
        {
            var entry = existing[i];
            if (string.Equals(entry.SkillId, cleanSkillId, StringComparison.Ordinal) && entry.Inhibited != inhibited)
            {
                updated[i] = entry with { Inhibited = inhibited };
                changed = true;
            }
            else
            {
                updated[i] = entry;
            }
        }

        if (!changed)
        {
            return;
        }

        var next = State with
        {
            Version = State.Version + 1,
            SkillHeads = updated,
        };

        await Save(next, new DecisionGateJournaled(cleanSkillId, next.Version, $"inhibit-skill:{cleanSkillId}:{inhibited}"));
        InvalidateCaches();
        EnsureCachesUpToDate();
    }

    private async Task<(string? ChosenAction, double Confidence)?> TryEscalateToJevAsync(
        string domain,
        DecisionStimulus stimulus,
        CancellationToken ct)
    {
        var criteria = new Dictionary<string, string?>(stimulus.CandidateActions.Length, StringComparer.Ordinal);
        foreach (var candidate in stimulus.CandidateActions)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                criteria[candidate] = null;
            }
        }

        if (criteria.Count == 0)
        {
            return null;
        }

        var request = new SystemOneRequest(
            State: stimulus.ContextText,
            Questions: new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
            {
                [domain] = new SystemOneQuestion.Choice($"Select best action for domain '{domain}'.", criteria),
            });

        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var result = httpSystemOne is not null && await httpSystemOne.IsReadyAsync(ct).ConfigureAwait(true)
                ? await httpSystemOne.Ask(request, ct).ConfigureAwait(true)
                : await LocalSystemOneEscalator.TryAskAsync(services, Id.Brain, request, ct, _logger).ConfigureAwait(true);

            if (result is null && Context.ClassOf("ai.systemone") is not null)
            {
                result = await Brain.Get<ISystemOne>(ISystemOne.Key(Id.Brain.Value)).Ask(request, ct).ConfigureAwait(true);
            }

            if (result is not null
                && result.Answers.TryGetValue(domain, out var answer)
                && answer is SystemOneAnswer.Choice choice
                && !string.IsNullOrWhiteSpace(choice.Value))
            {
                return (choice.Value, choice.Confidence);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "DecisionGateNeuron Jev escalation failed for domain '{Domain}'.", domain);
        }

        return null;
    }

    private void EnsureCachesUpToDate()
    {
        if (_cacheVersion == State.Version)
        {
            return;
        }

        _compiledCache.Clear();
        _outcomeSlabs.Clear();
        _centroidSlabs.Clear();
        _centroidOodFloors.Clear();
        _skillOverlaysByDomain.Clear();
        _domainToSkillIds.Clear();

        foreach (var dto in State.Heads ?? [])
        {
            _compiledCache[dto.Domain] = FromDto(dto);
        }

        foreach (var skillEntry in State.SkillHeads ?? [])
        {
            if (skillEntry.Inhibited)
            {
                continue;
            }

            var compiledHead = FromDto(skillEntry.Head);
            var (centroidSlab, oodFloor) = BuildSkillPrototypeOverlay(compiledHead, skillEntry.PrototypeVectors, skillEntry.PrototypeActions);
            var overlay = new CompiledSkillOverlay(skillEntry.SkillId, compiledHead, centroidSlab, oodFloor);
            _skillOverlaysByDomain.GetOrAdd(skillEntry.SkillDomainKey, static _ => []).Add(overlay);
            if (!string.IsNullOrWhiteSpace(skillEntry.SkillId))
            {
                _domainToSkillIds.GetOrAdd(skillEntry.SkillDomainKey, static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(skillEntry.SkillId);
                if (!string.Equals(skillEntry.SkillId, skillEntry.SkillDomainKey, StringComparison.OrdinalIgnoreCase))
                {
                    _skillOverlaysByDomain.GetOrAdd(skillEntry.SkillId, static _ => []).Add(overlay);
                }
            }
        }

        foreach (var group in (State.Outcomes ?? []).GroupBy(static o => o.Domain, StringComparer.Ordinal))
        {
            var items = group.ToArray();
            if (items.Length == 0)
            {
                continue;
            }

            var latest = items[^1];
            if (latest.Vector.Length == 0)
            {
                continue;
            }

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

            _outcomeSlabs[group.Key] = slab;

            // Build per-action L2 centroids and empirical in-distribution cosine floor to reject OOD foils
            var positiveItems = compatibleItems.Where(static i => i.OutcomeScore > 0.0).ToList();
            if (positiveItems.Count > 0)
            {
                var actionGroups = positiveItems.GroupBy(static i => i.Action, StringComparer.Ordinal).ToArray();
                var centroidSlab = new SimdOutcomeSlab(tag, Math.Max(4, actionGroups.Length));
                foreach (var ag in actionGroups)
                {
                    var centroid = new float[tag.Dimensions];
                    foreach (var row in ag)
                    {
                        for (var d = 0; d < tag.Dimensions; d++)
                        {
                            centroid[d] += row.Vector[d];
                        }
                    }

                    SimdOutcomeSlab.NormalizeInPlace(centroid);
                    centroidSlab.Add(centroid, ag.Key, 1.0, tag);
                }

                _centroidSlabs[group.Key] = centroidSlab;

                var minTrainSim = float.MaxValue;
                foreach (var row in positiveItems)
                {
                    var hits = centroidSlab.ScoreTopK(row.Vector, topK: 1);
                    if (hits.Length > 0 && hits[0].Similarity < minTrainSim)
                    {
                        minTrainSim = hits[0].Similarity;
                    }
                }

                if (minTrainSim < float.MaxValue)
                {
                    var baseFloor = tag.Dimensions <= 64 ? 0.50f : 0.16f;
                    _centroidOodFloors[group.Key] = Math.Clamp(MathF.Max(baseFloor, minTrainSim * 0.55f), 0.12f, 0.72f);
                }
            }
        }

        // For personal skill-level heads (e.g. "intochat/codebase-guardian"), ensure their OOD centroid slab
        // also retains active mounted skill prototypes across covered sub-domains so sub-domain C# turns
        // pass the personal head's OOD check rather than falling back to static un-recompiled overlays.
        foreach (var (headDomain, compiledHead) in _compiledCache)
        {
            if (!_skillOverlaysByDomain.TryGetValue(headDomain, out var skillOverlays) || skillOverlays.Count == 0)
            {
                continue;
            }

            var d = compiledHead.Tag.Dimensions;
            var mergedSlab = new SimdOutcomeSlab(compiledHead.Tag, Math.Max(8, skillOverlays.Count * 6 + 4));
            if (_centroidSlabs.TryGetValue(headDomain, out var existingSlab) && existingSlab.Dimensions == d)
            {
                for (var r = 0; r < existingSlab.Count; r++)
                {
                    var rowAction = existingSlab.GetAction(r);
                    mergedSlab.Add(existingSlab.GetRow(r), rowAction, 1.0, compiledHead.Tag);
                }
            }

            var minSkillFloor = _centroidOodFloors.TryGetValue(headDomain, out var existingFloor) ? existingFloor : (d <= 64 ? 0.50f : 0.16f);
            foreach (var ov in skillOverlays)
            {
                if (ov.CentroidSlab is { Count: > 0 } s && s.Dimensions == d)
                {
                    for (var r = 0; r < s.Count; r++)
                    {
                        mergedSlab.Add(s.GetRow(r), s.GetAction(r), 1.0, compiledHead.Tag);
                    }

                    minSkillFloor = Math.Min(minSkillFloor, ov.OodFloor);
                }
            }

            if (mergedSlab.Count > 0)
            {
                _centroidSlabs[headDomain] = mergedSlab;
                _centroidOodFloors[headDomain] = minSkillFloor;
            }
        }

        _cacheVersion = State.Version;
    }

    private bool TryResolvePersonalHead(
        string domain,
        int expectedDimensions,
        string? explicitRepresentation,
        out CompiledDecisionHead head,
        out string headCacheDomain)
    {
        if (_compiledCache.TryGetValue(domain, out var direct))
        {
            head = direct;
            headCacheDomain = domain;
            return true;
        }

        if (_domainToSkillIds.TryGetValue(domain, out var skillIds))
        {
            var repTrim = string.IsNullOrWhiteSpace(explicitRepresentation) ? null : explicitRepresentation.Trim();
            foreach (var skillId in skillIds)
            {
                if (_compiledCache.TryGetValue(skillId, out var skillHead)
                    && skillHead.Tag.Dimensions == expectedDimensions
                    && (repTrim is null || string.Equals(skillHead.Tag.Representation, repTrim, StringComparison.Ordinal)))
                {
                    head = skillHead;
                    headCacheDomain = skillId;
                    return true;
                }
            }
        }

        head = null!;
        headCacheDomain = domain;
        return false;
    }

    private static (SimdOutcomeSlab? CentroidSlab, float OodFloor) BuildSkillPrototypeOverlay(
        CompiledDecisionHead head,
        float[] prototypeVectors,
        string[] prototypeActions)
    {
        var d = head.Tag.Dimensions;
        if (d <= 0 || prototypeActions.Length == 0 || prototypeVectors.Length != prototypeActions.Length * d)
        {
            return (null, head.Tag.Dimensions <= 64 ? 0.50f : 0.16f);
        }

        var grouped = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < prototypeActions.Length; i++)
        {
            var action = prototypeActions[i];
            if (string.IsNullOrWhiteSpace(action))
            {
                continue;
            }

            if (!grouped.TryGetValue(action, out var list))
            {
                list = [];
                grouped[action] = list;
            }

            list.Add(i);
        }

        if (grouped.Count == 0)
        {
            return (null, head.Tag.Dimensions <= 64 ? 0.50f : 0.16f);
        }

        var centroidSlab = new SimdOutcomeSlab(head.Tag, Math.Max(4, grouped.Count));
        foreach (var (action, indices) in grouped)
        {
            var centroid = new float[d];
            foreach (var rowIdx in indices)
            {
                var row = prototypeVectors.AsSpan(rowIdx * d, d);
                for (var j = 0; j < d; j++)
                {
                    centroid[j] += row[j];
                }
            }

            SimdOutcomeSlab.NormalizeInPlace(centroid);
            centroidSlab.Add(centroid, action, 1.0, head.Tag);
        }

        var baseFloor = d <= 64 ? 0.45f : 0.14f;
        if (prototypeActions.Length <= grouped.Count)
        {
            return (centroidSlab, baseFloor);
        }

        var minProtoSim = float.MaxValue;
        foreach (var (_, indices) in grouped)
        {
            if (indices.Count <= 1)
            {
                continue;
            }

            foreach (var i in indices)
            {
                var row = prototypeVectors.AsSpan(i * d, d);
                var hits = centroidSlab.ScoreTopK(row, topK: 1);
                if (hits.Length > 0 && hits[0].Similarity < minProtoSim)
                {
                    minProtoSim = hits[0].Similarity;
                }
            }
        }

        var oodFloor = minProtoSim < float.MaxValue
            ? Math.Clamp(MathF.Max(baseFloor, minProtoSim * 0.55f), 0.12f, 0.72f)
            : baseFloor;
        return (centroidSlab, oodFloor);
    }

    private void InvalidateCaches() => _cacheVersion = -1;

    private void InvalidateDomainCache(string domain, DecisionGateState state)
    {
        if (_cacheVersion < 0)
        {
            return;
        }

        // Update compiled personal head for this domain only
        var headDto = (state.Heads ?? []).FirstOrDefault(h => string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase));
        if (headDto is not null)
        {
            _compiledCache[headDto.Domain] = FromDto(headDto);
        }
        else
        {
            _compiledCache.TryRemove(domain, out _);
        }

        // Rebuild outcome slab and centroid slab for this domain only
        _outcomeSlabs.TryRemove(domain, out _);
        _centroidSlabs.TryRemove(domain, out _);
        _centroidOodFloors.TryRemove(domain, out _);

        var items = (state.Outcomes ?? [])
            .Where(o => string.Equals(o.Domain, domain, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (items.Length > 0 && items[^1].Vector.Length > 0)
        {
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
            if (positiveItems.Count > 0)
            {
                var actionGroups = positiveItems.GroupBy(static i => i.Action, StringComparer.Ordinal).ToArray();
                var centroidSlab = new SimdOutcomeSlab(tag, Math.Max(4, actionGroups.Length));
                foreach (var ag in actionGroups)
                {
                    var centroid = new float[tag.Dimensions];
                    foreach (var row in ag)
                    {
                        for (var d = 0; d < tag.Dimensions; d++)
                        {
                            centroid[d] += row.Vector[d];
                        }
                    }

                    SimdOutcomeSlab.NormalizeInPlace(centroid);
                    centroidSlab.Add(centroid, ag.Key, 1.0, tag);
                }

                _centroidSlabs[domain] = centroidSlab;

                var minTrainSim = float.MaxValue;
                foreach (var row in positiveItems)
                {
                    var hits = centroidSlab.ScoreTopK(row.Vector, topK: 1);
                    if (hits.Length > 0 && hits[0].Similarity < minTrainSim)
                    {
                        minTrainSim = hits[0].Similarity;
                    }
                }

                if (minTrainSim < float.MaxValue)
                {
                    var baseFloor = tag.Dimensions <= 64 ? 0.50f : 0.16f;
                    _centroidOodFloors[domain] = Math.Clamp(MathF.Max(baseFloor, minTrainSim * 0.55f), 0.12f, 0.72f);
                }
            }
        }

        if (_compiledCache.TryGetValue(domain, out var compiledHead)
            && _skillOverlaysByDomain.TryGetValue(domain, out var skillOverlays)
            && skillOverlays.Count > 0)
        {
            var d = compiledHead.Tag.Dimensions;
            var mergedSlab = new SimdOutcomeSlab(compiledHead.Tag, Math.Max(8, skillOverlays.Count * 6 + 4));
            if (_centroidSlabs.TryGetValue(domain, out var existingSlab) && existingSlab.Dimensions == d)
            {
                for (var r = 0; r < existingSlab.Count; r++)
                {
                    mergedSlab.Add(existingSlab.GetRow(r), existingSlab.GetAction(r), 1.0, compiledHead.Tag);
                }
            }

            var minSkillFloor = _centroidOodFloors.TryGetValue(domain, out var existingFloor) ? existingFloor : (d <= 64 ? 0.50f : 0.16f);
            foreach (var ov in skillOverlays)
            {
                if (ov.CentroidSlab is { Count: > 0 } s && s.Dimensions == d)
                {
                    for (var r = 0; r < s.Count; r++)
                    {
                        mergedSlab.Add(s.GetRow(r), s.GetAction(r), 1.0, compiledHead.Tag);
                    }

                    minSkillFloor = Math.Min(minSkillFloor, ov.OodFloor);
                }
            }

            if (mergedSlab.Count > 0)
            {
                _centroidSlabs[domain] = mergedSlab;
                _centroidOodFloors[domain] = minSkillFloor;
            }
        }

        _cacheVersion = state.Version;
    }

    private static string NormalizeDomain(string domain) => domain.Trim();

    private static string NormalizeSkillAlias(string value)
    {
        var trimmed = value.Trim().ToLowerInvariant();
        if (trimmed.StartsWith("skill:", StringComparison.Ordinal))
        {
            trimmed = trimmed["skill:".Length..];
        }

        var slash = trimmed.IndexOf('/');
        return slash >= 0 && slash + 1 < trimmed.Length ? trimmed[(slash + 1)..] : trimmed;
    }

    private static string CanonicalizeOutcomeDomain(string rawDomain, SkillMountedHead[] skillHeads)
    {
        var clean = NormalizeDomain(rawDomain);
        if (skillHeads.Length == 0)
        {
            return clean;
        }

        var cleanAlias = NormalizeSkillAlias(clean);

        // Normalize short skill-level slug alias (e.g. "codebase-guardian" <-> "intochat/codebase-guardian")
        var skillAliasMatch = skillHeads.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(s.SkillId)
            && string.Equals(NormalizeSkillAlias(s.SkillId), cleanAlias, StringComparison.OrdinalIgnoreCase));
        if (skillAliasMatch is not null)
        {
            return skillAliasMatch.SkillId;
        }

        // Exact sub-domain match (e.g. "csharp.review-and-antipattern-gate" under "intochat/codebase-guardian")
        foreach (var s in skillHeads)
        {
            if (string.Equals(s.SkillDomainKey, clean, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Head.Domain, clean, StringComparison.OrdinalIgnoreCase))
            {
                return clean;
            }
        }

        return clean;
    }

    private static SkillMountedHead[] FindMatchingSkillHeads(
        SkillMountedHead[] skillHeads,
        string normalizedDomain,
        string? actionHint)
    {
        if (skillHeads.Length == 0)
        {
            return [];
        }

        var cleanAlias = NormalizeSkillAlias(normalizedDomain);
        var matches = skillHeads
            .Where(s => !s.Inhibited && (
                string.Equals(s.SkillDomainKey, normalizedDomain, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Head.Domain, normalizedDomain, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.SkillId, normalizedDomain, StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeSkillAlias(s.SkillId), cleanAlias, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (matches.Length <= 1 || string.IsNullOrWhiteSpace(actionHint))
        {
            return matches;
        }

        var cleanAction = actionHint.Trim();
        var actionMatched = matches
            .Where(s => s.Head.Actions.Contains(cleanAction, StringComparer.OrdinalIgnoreCase)
                || s.PrototypeActions.Contains(cleanAction, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        return actionMatched.Length > 0 ? actionMatched : matches;
    }

    private static float[] NormalizeCopy(float[] vector)
    {
        var copy = (float[])vector.Clone();
        SimdOutcomeSlab.NormalizeInPlace(copy);
        return copy;
    }

    private static CompiledDecisionHeadDto ToDto(CompiledDecisionHead head) => new(
        HeadId: head.HeadId,
        Domain: head.Domain,
        HeadKind: head.Kind.ToString(),
        VectorTagProfile: head.Tag.Encoder,
        ReaderRevision: head.Tag.ReaderRevision,
        Representation: head.Tag.Representation,
        Dimensions: head.Tag.Dimensions,
        Actions: head.Actions,
        Weights: head.Weights,
        Biases: head.Biases,
        Temperature: head.Temperature,
        AbstentionThreshold: head.AbstentionThreshold,
        ReportEce: head.ReportEce,
        IsCalibrated: head.IsCalibrated,
        WeightsSha256: head.WeightsSha256);

    private static CompiledDecisionHead FromDto(CompiledDecisionHeadDto dto)
    {
        var kind = Enum.TryParse<HeadKind>(dto.HeadKind, ignoreCase: true, out var parsed)
            ? parsed
            : HeadKind.CosineAbstention;
        var tag = new VectorTag(
            Encoder: dto.VectorTagProfile,
            ReaderRevision: Math.Max(1, dto.ReaderRevision),
            Representation: dto.Representation,
            Dimensions: Math.Max(1, dto.Dimensions),
            Fields: ["context"]);
        return new CompiledDecisionHead(
            dto.HeadId,
            dto.Domain,
            kind,
            tag,
            dto.Actions ?? [],
            dto.Weights ?? [],
            dto.Biases ?? [],
            dto.Temperature,
            dto.AbstentionThreshold,
            dto.ReportEce,
            dto.IsCalibrated,
            dto.WeightsSha256);
    }
}
