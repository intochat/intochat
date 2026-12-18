using System.Diagnostics;
using DigitalBrain.Access;
using DigitalBrain.Decisions;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.SystemOne;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Decisions;

/// <summary>
/// Unified System-1 Decision Gate (<c>[Neuron("ai.decision-gate")]</c>).
/// Thin Orleans grain shell delegating SIMD evaluation, caching, and compilation to <see cref="DecisionGateEngine"/>.
/// </summary>
[Neuron("ai.decision-gate")]
internal sealed class DecisionGateNeuron(
    HttpSystemOne? httpSystemOne = null,
    IServiceProvider? services = null,
    EdgeAuthority? edgeAuthority = null,
    TimeProvider? clock = null,
    ILogger<DecisionGateNeuron>? logger = null) : Neuron<DecisionGateState>, IDecisionGate
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DecisionGateNeuron>.Instance;
    private readonly DecisionGateEngine _engine = new(clock ?? TimeProvider.System);

    [On]
    public Task On(DecisionStimulus stimulus) => EvaluateAsync(stimulus, CancellationToken.None);

    [On]
    public Task On(DecisionOutcome outcome) => RecordOutcomeAsync(outcome, CancellationToken.None);

    public async Task<DecisionGateResult> EvaluateAsync(DecisionStimulus stimulus, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        ArgumentException.ThrowIfNullOrWhiteSpace(stimulus.Domain);

        var sw = Stopwatch.StartNew();
        var local = _engine.EvaluateLocal(State, stimulus);
        if (local.Hit && !string.IsNullOrWhiteSpace(local.ChosenAction) && !string.IsNullOrWhiteSpace(local.Source))
        {
            sw.Stop();
            var elapsed = sw.Elapsed.TotalMilliseconds;
            await Publish(new DecisionMade(local.CanonicalDomain, local.ChosenAction, local.Confidence, local.Source, elapsed));
            return new DecisionGateResult(false, local.ChosenAction, local.Confidence, local.Source, elapsed, local.IsCalibrated);
        }

        if (stimulus.AllowEscalation && stimulus.CandidateActions is { Length: > 0 } && !string.IsNullOrWhiteSpace(stimulus.ContextText))
        {
            var escalated = await TryEscalateToJevAsync(local.CanonicalDomain, stimulus, ct).ConfigureAwait(true);
            if (escalated is { ChosenAction: { } chosenAction, Confidence: >= 0.50 })
            {
                sw.Stop();
                var elapsed = sw.Elapsed.TotalMilliseconds;
                await Publish(new DecisionMade(local.CanonicalDomain, chosenAction, escalated.Value.Confidence, "jev-escalation", elapsed));
                return new DecisionGateResult(false, chosenAction, escalated.Value.Confidence, "jev-escalation", elapsed, local.IsCalibrated);
            }
        }

        sw.Stop();
        var abstainedMs = sw.Elapsed.TotalMilliseconds;
        await Publish(new DecisionAbstained(local.CanonicalDomain, "No calibrated head or outcome precedent exceeded threshold.", 0.0));
        return new DecisionGateResult(true, null, 0.0, "abstain", abstainedMs, local.IsCalibrated);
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
        var (candidateHeads, maxCompiledVersion) = _engine.SelectBatchCandidates(State, vectorRepresentation, includeEngineeringDomains);

        DecisionBatchMatch? bestMatch = null;
        var matches = new List<DecisionBatchMatch>();
        foreach (var h in candidateHeads)
        {
            var useFeatureVector = featureVector is { Length: > 0 }
                && string.Equals(h.Representation, vectorRepresentation, StringComparison.Ordinal)
                && (h.Dimensions <= 0 || h.Dimensions == featureVector.Length);
            var stimulus = new DecisionStimulus(h.Domain, contextText, h.Actions ?? [], useFeatureVector ? featureVector : null, useFeatureVector ? vectorRepresentation : null, allowEscalation);
            var res = await EvaluateAsync(stimulus, ct).ConfigureAwait(true);
            if (!res.Abstained && !string.IsNullOrWhiteSpace(res.ChosenAction))
            {
                var match = new DecisionBatchMatch(h, res);
                matches.Add(match);
                var isNewCompiled = h.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase);
                var isBestCompiled = bestMatch?.Head.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase) ?? false;
                if (bestMatch is null || (isNewCompiled && !isBestCompiled) || res.Confidence > bestMatch.Result.Confidence)
                { bestMatch = match; }
            }
        }

        sw.Stop();
        return new DecisionBatchResult(bestMatch, [.. matches], maxCompiledVersion, sw.Elapsed.TotalMilliseconds);
    }

    public async Task RecordOutcomeAsync(DecisionOutcome outcome, CancellationToken ct = default)
        => _ = await RecordOutcomeWithReceiptAsync(outcome, ct).ConfigureAwait(true);

    public async Task<DecisionOutcomeResult> RecordOutcomeWithReceiptAsync(DecisionOutcome outcome, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome.Domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(outcome.Action);
        ct.ThrowIfCancellationRequested();

        var (next, domain, shouldAutoCompile, nextSinceCompile, currentCompileVersion, activeHeadId) = await _engine.PrepareOutcomeAsync(State, outcome, ct).ConfigureAwait(true);
        await Save(next, new DecisionGateJournaled(domain, next.Version, "record-outcome"));
        _engine.InvalidateDomainCache(domain, next);

        if (shouldAutoCompile)
        {
            var compiled = await CompileHeadAsync(domain, ct).ConfigureAwait(true);
            var afterCounter = (State.DomainCounts ?? []).FirstOrDefault(c => string.Equals(c.Domain, domain, StringComparison.OrdinalIgnoreCase));
            return new DecisionOutcomeResult(domain, State.Version, 0, true, compiled.HeadId, afterCounter?.CompileCount ?? (currentCompileVersion + 1));
        }

        return new DecisionOutcomeResult(domain, State.Version, nextSinceCompile, false, activeHeadId, currentCompileVersion);
    }

    public async Task<CompiledDecisionHeadDto> CompileHeadAsync(string domain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ct.ThrowIfCancellationRequested();

        var (next, dto, normalizedDomain) = _engine.CompileHeadState(State, domain);
        await Save(next, new DecisionGateJournaled(normalizedDomain, next.Version, "compile-head"));
        _engine.InvalidateDomainCache(normalizedDomain, next);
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

    public async Task MountSkillHeadAsync(string skillId, CompiledDecisionHeadDto head, float[]? prototypeVectors = null, string[]? prototypeActions = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ArgumentNullException.ThrowIfNull(head);
        ArgumentException.ThrowIfNullOrWhiteSpace(head.Domain);
        ct.ThrowIfCancellationRequested();

        var cleanSkillId = skillId.Trim();
        var cleanDomain = DecisionGateEngine.NormalizeDomain(head.Domain);
        var normalizedHead = head with { Domain = cleanDomain, OwnerSkillId = cleanSkillId };
        var vectors = prototypeVectors is { Length: > 0 } ? (float[])prototypeVectors.Clone() : [];
        var actions = prototypeActions is { Length: > 0 } ? (string[])prototypeActions.Clone() : [];
        if (actions.Length > 0 && normalizedHead.Dimensions > 0 && vectors.Length != actions.Length * normalizedHead.Dimensions)
        {
            throw new ArgumentException($"Prototype vector length ({vectors.Length}) must equal prototypeActions.Length * head.Dimensions ({actions.Length * normalizedHead.Dimensions}).", nameof(prototypeVectors));
        }

        var mounted = new SkillMountedHead(cleanSkillId, cleanDomain, normalizedHead, false, vectors, actions);
        var updatedSkillHeads = (State.SkillHeads ?? []).Where(s => !(string.Equals(s.SkillId, cleanSkillId, StringComparison.Ordinal) && string.Equals(s.SkillDomainKey, cleanDomain, StringComparison.Ordinal))).Append(mounted).ToArray();
        var next = State with { Version = State.Version + 1, SkillHeads = updatedSkillHeads };
        await Save(next, new DecisionGateJournaled(cleanDomain, next.Version, $"mount-skill:{cleanSkillId}"));
        _engine.InvalidateCaches();
        _engine.EnsureCachesUpToDate(State);
    }

    public async Task RemoveSkillHeadAsync(string skillId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();
        var cleanSkillId = skillId.Trim();
        var existing = State.SkillHeads ?? [];
        var remaining = existing.Where(s => !string.Equals(s.SkillId, cleanSkillId, StringComparison.Ordinal)).ToArray();
        if (remaining.Length == existing.Length) { return; }
        var next = State with { Version = State.Version + 1, SkillHeads = remaining };
        await Save(next, new DecisionGateJournaled(cleanSkillId, next.Version, $"remove-skill:{cleanSkillId}"));
        _engine.InvalidateCaches();
        _engine.EnsureCachesUpToDate(State);
    }

    public async Task InhibitSkillHeadAsync(string skillId, bool inhibited, CancellationToken ct = default)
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
            { updated[i] = entry with { Inhibited = inhibited }; changed = true; }
            else { updated[i] = entry; }
        }
        if (!changed) { return; }
        var next = State with { Version = State.Version + 1, SkillHeads = updated };
        await Save(next, new DecisionGateJournaled(cleanSkillId, next.Version, $"inhibit-skill:{cleanSkillId}:{inhibited}"));
        _engine.InvalidateCaches();
        _engine.EnsureCachesUpToDate(State);
    }

    private async Task<(string? ChosenAction, double Confidence)?> TryEscalateToJevAsync(string domain, DecisionStimulus stimulus, CancellationToken ct)
    {
        var criteria = new Dictionary<string, string?>(stimulus.CandidateActions.Length, StringComparer.Ordinal);
        foreach (var candidate in stimulus.CandidateActions) { if (!string.IsNullOrWhiteSpace(candidate)) { criteria[candidate] = null; } }
        if (criteria.Count == 0) { return null; }

        var request = new SystemOneRequest(stimulus.ContextText, new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
        { [domain] = new SystemOneQuestion.Choice($"Select best action for domain '{domain}'.", criteria) });

        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var result = httpSystemOne is not null && await httpSystemOne.IsReadyAsync(ct).ConfigureAwait(true)
                ? await httpSystemOne.Ask(request, ct).ConfigureAwait(true)
                : await LocalSystemOneEscalator.TryAskAsync(services, Id.Brain, request, ct, _logger).ConfigureAwait(true);

            if (result is null && Context.ClassOf("ai.systemone") is not null)
            { result = await Brain.Get<ISystemOne>(ISystemOne.Key(Id.Brain.Value)).Ask(request, ct).ConfigureAwait(true); }

            if (result is not null && result.Answers.TryGetValue(domain, out var answer) && answer is SystemOneAnswer.Choice choice && !string.IsNullOrWhiteSpace(choice.Value))
            { return (choice.Value, choice.Confidence); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "DecisionGateNeuron Jev escalation failed for domain '{Domain}'.", domain);
        }
        return null;
    }
}
