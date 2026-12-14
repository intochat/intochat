using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Live topology &amp; cognitive telemetry delta frame emitted every &gt;=150 ms to <c>WholeBrainGraphService</c> / <c>ui/lib/src/brain_viz</c>
/// visualizing Graph B Hebbian edge weight growth, active <see cref="StablePattern"/> highlights, Fractal Dimension, and System-1 offload %.
/// </summary>
public sealed record ResonanceVizDelta(
    string BrainId,
    long Tick,
    double ActiveRatio,
    double FractalDimension,
    IReadOnlyList<(string NodeId, float Activation, int HierarchyLevel)> ActiveNodes,
    IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> UpdatedSynapses,
    IReadOnlyList<StablePattern> ActivePatterns,
    long TimestampUnixMs,
    double System1OffloadRatio = 0.0,
    int PromotedRuleCount = 0);

/// <summary>Single recorded System-2 teacher episode used for Hebbian co-activation and counterfactual Sleep rule synthesis.</summary>
public sealed record CognitiveEpisodeTrace(
    string EpisodeId,
    string Utterance,
    string ReplyText,
    IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> ToolCalls,
    IReadOnlyList<string> ActiveConceptIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

/// <summary>Immutable Content-Addressed Merkle DAG commit ("Git for consciousness") checkpointed during Sleep Consolidation.</summary>
public sealed record ConsciousnessDagCommit(
    string CommitCid,
    string? ParentCommitCid,
    long Tick,
    long TimestampUnixMs,
    int NodeCount,
    int EdgeCount,
    int PromotedRulesCount,
    string[] ShardCids);

/// <summary>Rolling live diagnostic scorecard for Jarvis System-1 vs. System-2 cognitive performance.</summary>
public sealed record JarvisReadinessScorecard(
    string BrainId,
    long CurrentTick,
    int NodeCount,
    int EdgeCount,
    int ConsolidatedPatternCount,
    int PromotedRuleCount,
    int RejectedPoisonedRuleCount,
    long System1FastPathHits,
    long System2TeacherEscalations,
    double System1OffloadPercent,
    double FractalDimension,
    double LastFastPathLatencyMs,
    string? HeadMerkleCommitCid,
    double BytesPerEpisodeCompressionRatio);

/// <summary>Outcome of evaluating the System-1 Decision Gate <c>G(W)</c> on an incoming turn.</summary>
public sealed record SystemOneGateDecision(
    bool HitFastPath,
    string? WinningPatternId,
    string? WinningRuleId,
    float PatternCohesion,
    float RunnerUpMargin,
    float NetInhibition,
    string? GroundedReplyText,
    IReadOnlyList<PlannedRuleCapabilityWire> PlannedCalls,
    double ElapsedMilliseconds,
    ResonanceWaveResult Wave,
    string? ResonantPlaybookBlock = null,
    string[]? PreferredToolHints = null);

/// <summary>
/// Learned or seeded high-cohesion engineering/design playbook stored in Graph B &amp; <see cref="IBrainVectorStore"/>
/// so creative multi-step turns (build-break diagnosis, FigCraft UI redesign, module refactoring) inject exact architectural
/// laws, target files, and ordered tool recipes in &lt; 10 ms on Turn 1.
/// </summary>
public sealed record EngineeringPlaybook(
    string PlaybookId,
    string Title,
    string[] TriggerConcepts,
    string[] OrderedToolRecipe,
    string[] TargetFilesAndArtifacts,
    string[] StandingConstraints,
    float QualityScore = 1.0f);

internal sealed record PersistedToolCallWire(
    string ToolName,
    string ArgumentsJson,
    string ResultJson);

internal sealed record PersistedEpisodeJournalWire(
    string EpisodeId,
    string Utterance,
    string ReplyText,
    PersistedToolCallWire[] ToolCalls,
    string[] ActiveConceptIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

internal sealed record PersistedOverrideTriggerWire(
    string OverrideId,
    string[] TriggerConcepts,
    string[] InhibitedRules,
    string RawText,
    long TimestampUnixMs);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ConsciousnessDagCommit))]
[JsonSerializable(typeof(EngineeringPlaybook))]
[JsonSerializable(typeof(EngineeringPlaybook[]))]
[JsonSerializable(typeof(PersistedToolCallWire))]
[JsonSerializable(typeof(PersistedEpisodeJournalWire))]
[JsonSerializable(typeof(PersistedOverrideTriggerWire))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class ResonanceCheckpointJsonContext : JsonSerializerContext;

/// <summary>
/// Out-of-process jailed evaluator for 5-15 LOC pure C# fractal <see cref="RuleExpression"/> nodes via <see cref="IRoslynSandboxBridge"/>.
/// Never loads <c>Microsoft.CodeAnalysis.*</c> inside the Native AOT Kernel process; compiles and executes inside <c>IntoChat.OS.Sandbox</c>'s
/// collectible <c>AppLoadContext</c> delegate cache with <c>PeMetadataSafetyVerifier</c>, timeout, and allocation quotas.
/// </summary>
public sealed class SandboxedRuleExpressionEvaluator(IRoslynSandboxBridge? sandboxBridge = null) : IRuleExpressionEvaluator
{
    public const int MaxAllowedLines = 30;

    private static readonly string[] ForbiddenTokens =
    [
        "System.IO",
        "System.Net",
        "System.Diagnostics.Process",
        "System.Reflection.Emit",
        "DllImport",
        "LibraryImport",
        "unsafe ",
        "Environment.Exit",
    ];

    public async ValueTask<(bool Valid, string? CompiledSha256, string[] Errors)> ValidateAndCompileAsync(
        RuleExpression rule,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var preErrors = PrecheckSource(rule.RuleId, rule.CSharpExpressionSource);
        if (preErrors.Length > 0)
        {
            return (false, null, preErrors);
        }

        var bridge = sandboxBridge ?? IRoslynSandboxBridge.TestDefault;
        if (bridge is null)
        {
            return (true, ComputeSourceSha256(rule.CSharpExpressionSource), []);
        }

        var wrapped = $$"""
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using System.Linq;
            using System.Text.RegularExpressions;

            return;

            public static class FractalRuleCheck
            {
                public sealed class Box { public bool Abstained { get; init; } }
                public static Box Abstain(string? r = null) => new Box { Abstained = true };
                public static Box Reply(string t, object? v = null) => new Box();
                public static Box Call(string n, string a, string? r = null) => new Box();
                public static Box CallMany((string Tool, string ArgsJson)[] c, string? r = null) => new Box();
                public static string JsonEscape(string? s) => s ?? string.Empty;

                public static object? EvaluateFractalRule(
                    IReadOnlyDictionary<string, string> ctx,
                    long seed,
                    string utterance,
                    IReadOnlyDictionary<string, float> frontier)
                {
                    {{rule.CSharpExpressionSource}}
                }
            }
            """;
        var resp = await bridge.CompileBehaviorAsync(
            new CompileScriptWireRequest($"fractal-rule/{rule.RuleId}", [new SourceFileEntry("Rule.cs", wrapped)], IsPackage: false),
            ct).ConfigureAwait(false);
        return (resp.Succeeded, resp.Sha256, resp.Errors);
    }

    /// <summary>Executes the compiled pure C# <see cref="RuleExpression"/> inside the out-of-process jailed sandbox.</summary>
    public async ValueTask<EvaluateRuleWireResponse> EvaluateRuleInJailAsync(
        RuleExpression rule,
        string? utterance = null,
        IReadOnlyDictionary<string, float>? activeFrontier = null,
        IReadOnlyDictionary<string, string>? extraBindings = null,
        int timeoutMs = 25,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var preErrors = PrecheckSource(rule.RuleId, rule.CSharpExpressionSource);
        if (preErrors.Length > 0)
        {
            return new EvaluateRuleWireResponse(false, true, string.Empty, null, null, [], 0, 0, preErrors);
        }

        var merged = new Dictionary<string, string>(rule.ContextBindings, StringComparer.Ordinal);
        if (extraBindings is not null)
        {
            foreach (var (k, v) in extraBindings)
            {
                merged[k] = v;
            }
        }

        var frontierDict = activeFrontier is null
            ? new Dictionary<string, float>(StringComparer.Ordinal)
            : new Dictionary<string, float>(activeFrontier, StringComparer.Ordinal);

        var bridge = sandboxBridge ?? IRoslynSandboxBridge.TestDefault;
        if (bridge is not null)
        {
            try
            {
                return await bridge.EvaluateRuleAsync(
                    new EvaluateRuleWireRequest(
                        rule.RuleId,
                        rule.CSharpExpressionSource,
                        rule.Seed,
                        merged,
                        utterance,
                        frontierDict,
                        TimeoutMs: timeoutMs),
                    ct).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // Fall back to deterministic AST interpreter only when a minimal mock IRoslynSandboxBridge lacks EvaluateRuleAsync
            }
        }

        return EvaluateDeterministicFallback(rule, merged, utterance ?? string.Empty);
    }

    public async ValueTask<object?> EvaluateAsync(
        string ruleId,
        string csharpExpression,
        IReadOnlyDictionary<string, string> bindings,
        long seed,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(bindings);

        var rule = new RuleExpression(ruleId, csharpExpression, seed, bindings, Score: 1.0f, HierarchyLevel: 1);
        var outcome = await EvaluateRuleInJailAsync(rule, ct: ct).ConfigureAwait(false);
        if (!outcome.Succeeded)
        {
            throw new InvalidOperationException($"RuleExpression '{ruleId}' failed safety/execution gate: {string.Join("; ", outcome.Errors)}");
        }

        return outcome.ResponseText ?? outcome.ResultValueJson ?? outcome.CompiledSha256;
    }

    private static string[] PrecheckSource(string ruleId, string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return ["RuleExpression C# source cannot be empty."];
        }

        var nonEmptyLines = source
            .Split('\n')
            .Select(static l => l.Trim())
            .Count(static l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        if (nonEmptyLines > MaxAllowedLines)
        {
            return [$"Fractal RuleExpression '{ruleId}' has {nonEmptyLines} LOC, exceeding {MaxAllowedLines} LOC maximum."];
        }

        foreach (var forbidden in ForbiddenTokens)
        {
            if (source.Contains(forbidden, StringComparison.Ordinal))
            {
                return [$"Fractal RuleExpression '{ruleId}' contains forbidden token '{forbidden}'."];
            }
        }

        return [];
    }

    private static string ComputeSourceSha256(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    private static EvaluateRuleWireResponse EvaluateDeterministicFallback(
        RuleExpression rule,
        Dictionary<string, string> bindings,
        string utterance)
    {
        // Used only in isolated unit tests when no out-of-process IntoChat.OS.Sandbox bridge is wired
        var sha = ComputeSourceSha256(rule.CSharpExpressionSource);
        if (bindings.TryGetValue("anchors", out var anchorCsv) && !string.IsNullOrWhiteSpace(anchorCsv))
        {
            var anchors = anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (anchors.Length > 0 && !anchors.Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase)))
            {
                return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], 4, 0, []);
            }
        }

        if (bindings.TryGetValue("__synthesized_step_count", out var rawStepCount)
            && int.TryParse(rawStepCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stepCount)
            && stepCount >= 2)
        {
            var replyTemplate = bindings.GetValueOrDefault("__synthesized_reply_template", "Completed workflow.");
            if (!TryBindMultiStepTemplates(utterance, bindings, stepCount, replyTemplate, out var plannedSteps, out var boundMultiReply))
            {
                return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], 5, 0, []);
            }

            return new EvaluateRuleWireResponse(
                true,
                Abstained: false,
                sha,
                JsonSerializer.Serialize(boundMultiReply, ResonanceCheckpointJsonContext.Default.String),
                boundMultiReply,
                plannedSteps,
                10,
                0,
                []);
        }

        if (bindings.TryGetValue("__synthesized_tool", out var toolName))
        {
            var argsTemplate = bindings.GetValueOrDefault("__synthesized_args_template", "{}");
            var replyTemplate = bindings.GetValueOrDefault("__synthesized_reply_template", "Completed.");
            if (!TryBindTemplateSlots(utterance, bindings, argsTemplate, replyTemplate, out var boundArgs, out var boundReply))
            {
                return new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], 5, 0, []);
            }

            var calls = string.IsNullOrWhiteSpace(toolName)
                ? Array.Empty<PlannedRuleCapabilityWire>()
                : [new PlannedRuleCapabilityWire(toolName, boundArgs)];
            return new EvaluateRuleWireResponse(true, Abstained: false, sha, JsonSerializer.Serialize(boundReply, ResonanceCheckpointJsonContext.Default.String), boundReply, calls, 8, 0, []);
        }

        return new EvaluateRuleWireResponse(true, Abstained: false, sha, $"\"{sha}\"", sha, [], 5, 0, []);
    }

    private static bool TryBindMultiStepTemplates(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        int stepCount,
        string replyTemplate,
        out PlannedRuleCapabilityWire[] planned,
        out string boundReply)
    {
        planned = [];
        boundReply = replyTemplate;
        var slotValues = new Dictionary<int, string>();
        var slotCount = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) ? sc : 0;

        for (var s = 0; s < slotCount; s++)
        {
            string? extracted = null;
            if (bindings.TryGetValue($"__slot_{s}_regex", out var pattern) && !string.IsNullOrWhiteSpace(pattern))
            {
                var m = Regex.Match(utterance, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (m.Success && m.Groups["val"].Success)
                {
                    extracted = m.Groups["val"].Value.Trim(' ', '.', ',', '!', '?', '"', '\'');
                }
            }

            if (extracted is null && bindings.TryGetValue($"__slot_{s}_candidates", out var candCsv) && !string.IsNullOrWhiteSpace(candCsv))
            {
                foreach (var candidate in candCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (utterance.Contains(candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        extracted = ExtractExactCaseToken(utterance, candidate);
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(extracted))
            {
                return false;
            }

            slotValues[s] = extracted;
            boundReply = boundReply.Replace($"{{SLOT_{s}}}", extracted, StringComparison.Ordinal);
        }

        var list = new PlannedRuleCapabilityWire[stepCount];
        for (var step = 0; step < stepCount; step++)
        {
            var tool = bindings.GetValueOrDefault($"__step_{step}_tool", string.Empty);
            var tpl = bindings.GetValueOrDefault($"__step_{step}_args", "{}");
            foreach (var (sIdx, val) in slotValues)
            {
                var escaped = val.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
                tpl = tpl.Replace($"{{SLOT_{sIdx}}}", escaped, StringComparison.Ordinal);
            }

            list[step] = new PlannedRuleCapabilityWire(tool, tpl);
        }

        planned = list;
        return true;
    }

    internal static bool TryBindTemplateSlots(
        string utterance,
        IReadOnlyDictionary<string, string> bindings,
        string argsTemplate,
        string replyTemplate,
        out string boundArgs,
        out string boundReply)
    {
        boundArgs = argsTemplate;
        boundReply = replyTemplate;

        var slotCount = int.TryParse(bindings.GetValueOrDefault("__slot_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sc) ? sc : 0;
        for (var s = 0; s < slotCount; s++)
        {
            var slotKey = $"__slot_{s}_regex";
            var allowedKey = $"__slot_{s}_candidates";
            string? extracted = null;

            if (bindings.TryGetValue(allowedKey, out var candCsv) && !string.IsNullOrWhiteSpace(candCsv))
            {
                foreach (var candidate in candCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (utterance.Contains(candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        extracted = ExtractExactCaseToken(utterance, candidate);
                        break;
                    }
                }
            }

            if (extracted is null && bindings.TryGetValue(slotKey, out var pattern) && !string.IsNullOrWhiteSpace(pattern))
            {
                var m = Regex.Match(utterance, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (m.Success && m.Groups["val"].Success)
                {
                    extracted = m.Groups["val"].Value.Trim(' ', '.', ',', '!', '?', '"', '\'');
                }
            }

            if (string.IsNullOrWhiteSpace(extracted))
            {
                return false;
            }

            var escaped = extracted.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            boundArgs = boundArgs.Replace($"{{SLOT_{s}}}", escaped, StringComparison.Ordinal);
            boundReply = boundReply.Replace($"{{SLOT_{s}}}", extracted, StringComparison.Ordinal);
        }

        return true;
    }

    private static string ExtractExactCaseToken(string utterance, string candidate)
    {
        var idx = utterance.IndexOf(candidate, StringComparison.OrdinalIgnoreCase);
        return idx >= 0 ? utterance.Substring(idx, candidate.Length) : candidate;
    }
}

/// <summary>
/// Per-brain Node-Based General Intelligence Coordinator uniting:
/// <list type="number">
///   <item>384-d Procrustes Multi-Compass Parallel Centroid Entry + <see cref="IBrainVectorStore"/> Top-K Spotlight.</item>
///   <item>Two-tier flat CSR Graph B Working Arena (<see cref="ResonanceArena"/>) hydrated on boot from <c>graphb.csr</c> / <see cref="IBrainGraphStore"/>.</item>
///   <item>Decision Gate <c>G(W)</c> &amp; jailed C# <see cref="RuleExpression"/> fast-path execution (&lt; 15 ms, 0 LLM tokens).</item>
///   <item>Background <c>HebbianSleepConsolidator</c> with Hybrid AST/Teacher C# rule synthesis, Positive + 32-Foil Counterfactual Replay, and FastCDC Merkle DAG checkpointing/rollback.</item>
/// </list>
/// </summary>
public sealed class BrainResonanceCoordinator
{
    public const float DefaultGateMinCohesion = 0.28f;
    public const float DefaultGateRunnerUpMargin = 0.12f;
    public const float DefaultGateMinVerificationScore = 0.90f;

    private static readonly TimeSpan VizMinInterval = TimeSpan.FromMilliseconds(150);
    private const int FastCdcChunkMin = 4096;
    private const int FastCdcChunkMax = 32768;

    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly IBrainCasStore? _casStore;
    private readonly SovereignGraphBCsrStore? _csrStore;
    private readonly SandboxedRuleExpressionEvaluator _ruleEvaluator;
    private readonly ProcrustesCompassAligner _aligner;
    private readonly TimeProvider _clock;

    private readonly ConcurrentDictionary<string, BrainCognitiveContext> _contexts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ResonanceVizDelta> _latestDeltas = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _lastVizUnixMs = new(StringComparer.Ordinal);

    public BrainResonanceCoordinator(
        IBrainVectorStore? vectorStore = null,
        IBrainGraphStore? graphStore = null,
        TimeProvider? clock = null,
        SovereignGraphBCsrStore? csrStore = null,
        IBrainCasStore? casStore = null,
        SandboxedRuleExpressionEvaluator? ruleEvaluator = null,
        ProcrustesCompassAligner? aligner = null)
    {
        _vectorStore = vectorStore;
        _graphStore = graphStore;
        _clock = clock ?? TimeProvider.System;
        _csrStore = csrStore;
        _casStore = casStore;
        _ruleEvaluator = ruleEvaluator ?? new SandboxedRuleExpressionEvaluator();
        _aligner = aligner ?? new ProcrustesCompassAligner();
    }

    public event Action<ResonanceVizDelta>? OnVizDeltaPublished;

    public ProcrustesCompassAligner Aligner => _aligner;

    public SandboxedRuleExpressionEvaluator RuleEvaluator => _ruleEvaluator;

    public ResonanceArena ArenaFor(BrainId brain) => ContextFor(brain).Arena;

    public ResonanceVizDelta? GetLatestVizDelta(BrainId brain)
        => _latestDeltas.GetValueOrDefault(NormalizeBrainId(brain));

    public IReadOnlyList<EngineeringPlaybook> GetRegisteredPlaybooks(BrainId brain)
        => [.. ContextFor(brain).PlaybooksById.Values.OrderByDescending(static p => p.QualityScore)];

    /// <summary>
    /// Registers or upgrades an <see cref="EngineeringPlaybook"/> inside Graph B (<c>playbook:{id}</c> wired to concept &amp; tool synapses),
    /// <see cref="IBrainVectorStore"/>, and <see cref="IBrainGraphStore"/> so open-ended coding/design queries immediately wake its
    /// tool recipe, target files, and architectural invariants on Turn 1.
    /// </summary>
    public async ValueTask RegisterEngineeringPlaybookAsync(
        BrainId brain,
        EngineeringPlaybook playbook,
        float[]? embedding = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(playbook);
        ArgumentException.ThrowIfNullOrWhiteSpace(playbook.PlaybookId);

        await EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var ctx = ContextFor(brain);
        var nodeId = playbook.PlaybookId.StartsWith("playbook:", StringComparison.Ordinal)
            ? playbook.PlaybookId
            : $"playbook:{playbook.PlaybookId}";
        var normalized = playbook with { PlaybookId = nodeId };

        if (ctx.PlaybooksById.TryGetValue(nodeId, out var existing) && existing.QualityScore > normalized.QualityScore)
        {
            return;
        }

        ctx.PlaybooksById[nodeId] = normalized;
        var conceptNodes = normalized.TriggerConcepts
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Select(static c => c.StartsWith("concept:", StringComparison.Ordinal) ? c : $"concept:{c.Trim().ToLowerInvariant()}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var toolNodes = normalized.OrderedToolRecipe
            .Where(static t => !string.IsNullOrWhiteSpace(t))
            .Select(static t => $"tool:{t.Trim()}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        lock (ctx.Arena)
        {
            foreach (var c in conceptNodes)
            {
                ctx.Arena.UpsertSynapse(c, nodeId, Math.Clamp(0.68f * normalized.QualityScore, 0.25f, 0.96f), bidirectional: true);
            }

            foreach (var t in toolNodes)
            {
                ctx.Arena.UpsertSynapse(nodeId, t, 0.72f, bidirectional: false);
            }
        }

        var summaryBody = $"[EngineeringPlaybook] {normalized.Title} | Triggers: {string.Join(", ", normalized.TriggerConcepts)} | Tools: {string.Join(" -> ", normalized.OrderedToolRecipe)} | Files: {string.Join(", ", normalized.TargetFilesAndArtifacts)} | Laws: {string.Join("; ", normalized.StandingConstraints)}";
        var vec = embedding is { Length: > 0 }
            ? (embedding.Length == _aligner.TargetDimensions ? embedding : _aligner.Project(null, embedding))
            : HybridMemoryEmbedder.LocalDeterministicEmbed(summaryBody);
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();

        if (_vectorStore is not null && vec.Length > 0)
        {
            var serializedPlaybook = JsonSerializer.Serialize(normalized, ResonanceCheckpointJsonContext.Default.EngineeringPlaybook);
            await _vectorStore.UpsertBatchAsync(
                brain,
                "gi_playbooks",
                [
                    new VectorCompassEntry(
                        nodeId,
                        "engineering_playbook",
                        normalized.Title,
                        summaryBody,
                        vec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["playbookJson"] = serializedPlaybook,
                        }),
                ],
                ct).ConfigureAwait(false);
        }

        if (_csrStore is not null)
        {
            await _csrStore.SaveArenaSnapshotAsync(brain, ctx.Arena, ct).ConfigureAwait(false);
        }

        if (_graphStore is not null)
        {
            var serializedPlaybook = JsonSerializer.Serialize(normalized, ResonanceCheckpointJsonContext.Default.EngineeringPlaybook);
            var edges = conceptNodes
                .Select(c => new GraphEdgeRecord(c, nodeId, "TRIGGERS_PLAYBOOK", 0.75f, nowMs))
                .Concat(toolNodes.Select(t => new GraphEdgeRecord(nodeId, t, "RECOMMENDS_TOOL", 0.78f, nowMs)))
                .ToArray();
            await _graphStore.UpsertGraphBatchAsync(
                brain,
                [
                    new GraphNodeRecord(
                        nodeId,
                        ["EngineeringPlaybook", "Skill"],
                        new Dictionary<string, object?>
                        {
                            ["title"] = normalized.Title,
                            ["playbookJson"] = serializedPlaybook,
                            ["quality"] = normalized.QualityScore,
                        }),
                ],
                edges,
                ct).ConfigureAwait(false);
        }
    }

    private static (string? Block, string[]? PreferredTools) ResolveResonantPlaybookContext(
        BrainCognitiveContext ctx,
        ResonanceWaveResult wave,
        string utterance)
    {
        if (ctx.PlaybooksById.IsEmpty)
        {
            return (null, null);
        }

        var activeMap = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);
        var keywords = ExtractKeywords(utterance).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scored = new List<(EngineeringPlaybook Playbook, float Score)>();

        foreach (var pb in ctx.PlaybooksById.Values)
        {
            activeMap.TryGetValue(pb.PlaybookId, out var directAct);
            var conceptMatches = 0;
            foreach (var trig in pb.TriggerConcepts)
            {
                var clean = trig.StartsWith("concept:", StringComparison.Ordinal) ? trig["concept:".Length..] : trig;
                if (keywords.Contains(clean) || utterance.Contains(clean, StringComparison.OrdinalIgnoreCase))
                {
                    conceptMatches++;
                }
                else if (activeMap.TryGetValue($"concept:{clean.ToLowerInvariant()}", out var cAct) && cAct >= 0.25f)
                {
                    conceptMatches++;
                }
            }

            if (directAct < 0.18f && conceptMatches == 0)
            {
                continue;
            }

            var totalScore = (directAct * 0.65f + MathF.Min(1.0f, conceptMatches * 0.30f)) * Math.Clamp(pb.QualityScore, 0.5f, 1.5f);
            if (totalScore >= 0.28f)
            {
                scored.Add((pb, totalScore));
            }
        }

        if (scored.Count == 0)
        {
            return (null, null);
        }

        var top = scored.OrderByDescending(static s => s.Score).Take(2).ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("Graph B Resonant Engineering & Design Playbooks (woken in <10ms from GI memory):");
        var preferredTools = new List<string>();

        foreach (var (pb, score) in top)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- [{pb.Title}] (resonance={score:F2}): ");
            if (pb.OrderedToolRecipe.Length > 0)
            {
                sb.Append("Tool recipe: ").Append(string.Join(" -> ", pb.OrderedToolRecipe)).Append(". ");
                foreach (var t in pb.OrderedToolRecipe)
                {
                    if (!preferredTools.Contains(t, StringComparer.Ordinal))
                    {
                        preferredTools.Add(t);
                    }
                }
            }

            if (pb.TargetFilesAndArtifacts.Length > 0)
            {
                sb.Append("Key files/artifacts: ").Append(string.Join(", ", pb.TargetFilesAndArtifacts)).Append(". ");
            }

            if (pb.StandingConstraints.Length > 0)
            {
                sb.Append("Mandatory invariants: ").Append(string.Join(" | ", pb.StandingConstraints));
            }

            sb.AppendLine();
        }

        return (sb.ToString().TrimEnd(), preferredTools.Count > 0 ? [.. preferredTools] : null);
    }

    /// <summary>Ensures Graph B is hydrated once per brain from <c>graphb.csr</c> (warm boot &lt; 150 ms) or <c>RelateDB</c> (cold boot).</summary>
    public async ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default)
    {
        var ctx = ContextFor(brain);
        if (Volatile.Read(ref ctx.Hydrated) == 1)
        {
            return;
        }

        await ctx.HydrationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ctx.Hydrated == 1)
            {
                return;
            }

            var loadedFromCsr = _csrStore is not null && await _csrStore.TryHydrateArenaAsync(brain, ctx.Arena, ct).ConfigureAwait(false);
            if (loadedFromCsr)
            {
                lock (ctx.Arena)
                {
                    foreach (var ruleId in ctx.Arena.Rules.Keys)
                    {
                        var lastColon = ruleId.LastIndexOf(':');
                        if (lastColon > 0 && lastColon + 1 < ruleId.Length)
                        {
                            ctx.PromotedClusterSignatures[ruleId[(lastColon + 1)..]] = ruleId;
                        }
                    }
                }
            }
            else if (_graphStore is not null)
            {
                var edges = await _graphStore.LoadWorkingEdgesAsync(brain, maxEdges: 250_000, ct).ConfigureAwait(false);
                if (edges.Count > 0)
                {
                    lock (ctx.Arena)
                    {
                        foreach (var e in edges)
                        {
                            if (string.Equals(e.RelationshipType, "INHIBITS", StringComparison.OrdinalIgnoreCase) || e.Weight < 0f)
                            {
                                ctx.Arena.InhibitNode(e.FromNodeId, e.ToNodeId, e.Weight < 0f ? e.Weight : -1.0f);
                            }
                            else
                            {
                                ctx.Arena.UpsertSynapse(e.FromNodeId, e.ToNodeId, e.Weight, bidirectional: false);
                            }
                        }

                        _ = ctx.Arena.CompactCsr(materializeDecay: false);
                    }
                }
            }

            if (_vectorStore is not null)
            {
                try
                {
                    var storedPlaybooks = await _vectorStore.SearchTopKAsync(
                        brain,
                        collection: "gi_playbooks",
                        queryVector: ReadOnlyMemory<float>.Empty,
                        lexicalQuery: null,
                        filter: null,
                        topK: 128,
                        ct).ConfigureAwait(false);
                    foreach (var hit in storedPlaybooks)
                    {
                        if (hit.Metadata is not null
                            && hit.Metadata.TryGetValue("playbookJson", out var pbJson)
                            && !string.IsNullOrWhiteSpace(pbJson))
                        {
                            var parsedPb = JsonSerializer.Deserialize(pbJson, ResonanceCheckpointJsonContext.Default.EngineeringPlaybook);
                            if (parsedPb is not null)
                            {
                                ctx.PlaybooksById[parsedPb.PlaybookId] = parsedPb;
                            }
                        }
                    }

                    // Hydrate durable System-2 episode journal so pre-restart teaching turns pair seamlessly after cold reboot
                    var storedEpisodes = await _vectorStore.SearchTopKAsync(
                        brain,
                        collection: "gi_episode_journal",
                        queryVector: ReadOnlyMemory<float>.Empty,
                        lexicalQuery: null,
                        filter: null,
                        topK: 512,
                        ct).ConfigureAwait(false);
                    var hydratedTraces = new List<CognitiveEpisodeTrace>(storedEpisodes.Count);
                    foreach (var hit in storedEpisodes)
                    {
                        if (hit.Metadata is not null
                            && hit.Metadata.TryGetValue("episodeTraceJson", out var epJson)
                            && !string.IsNullOrWhiteSpace(epJson))
                        {
                            var wire = JsonSerializer.Deserialize(epJson, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire);
                            if (wire is not null)
                            {
                                hydratedTraces.Add(new CognitiveEpisodeTrace(
                                    wire.EpisodeId,
                                    wire.Utterance,
                                    wire.ReplyText,
                                    [.. wire.ToolCalls.Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson))],
                                    wire.ActiveConceptIds,
                                    wire.CanonicalEmbedding,
                                    wire.TimestampUnixMs));
                            }
                        }
                    }

                    foreach (var trace in hydratedTraces.OrderBy(static t => t.TimestampUnixMs))
                    {
                        ctx.RecordEpisode(trace);
                    }

                    // Hydrate 1-turn user inhibitory override triggers so -1.0f vetoes wake across cold restarts
                    var storedOverrides = await _vectorStore.SearchTopKAsync(
                        brain,
                        collection: "gi_overrides",
                        queryVector: ReadOnlyMemory<float>.Empty,
                        lexicalQuery: null,
                        filter: null,
                        topK: 128,
                        ct).ConfigureAwait(false);
                    foreach (var hit in storedOverrides.OrderBy(static h => h.OccurredAtUnixMs))
                    {
                        if (hit.Metadata is not null
                            && hit.Metadata.TryGetValue("overrideJson", out var ovJson)
                            && !string.IsNullOrWhiteSpace(ovJson))
                        {
                            var ov = JsonSerializer.Deserialize(ovJson, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire);
                            if (ov is not null)
                            {
                                lock (ctx.Arena)
                                {
                                    ctx.OverrideTriggers.Add((ov.TriggerConcepts, ov.InhibitedRules, ov.RawText));
                                }
                            }
                        }
                    }

                    // Hydrate FastCDC ConsciousnessDagCommit history so Merkle rollback works across cold restarts
                    var storedCommits = await _vectorStore.SearchTopKAsync(
                        brain,
                        collection: "gi_commits",
                        queryVector: ReadOnlyMemory<float>.Empty,
                        lexicalQuery: null,
                        filter: null,
                        topK: 128,
                        ct).ConfigureAwait(false);
                    foreach (var hit in storedCommits)
                    {
                        if (hit.Metadata is not null
                            && hit.Metadata.TryGetValue("commitJson", out var cmJson)
                            && !string.IsNullOrWhiteSpace(cmJson))
                        {
                            var cm = JsonSerializer.Deserialize(cmJson, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit);
                            if (cm is not null)
                            {
                                ctx.CommitsByCid[cm.CommitCid] = cm;
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    // Ignore malformed legacy playbook metadata during hydration; fresh playbooks overwrite cleanly.
                    Interlocked.Exchange(ref ctx.Hydrated, ctx.Hydrated);
                }
                foreach (var rule in ctx.Arena.Rules.Values)
                {
                    _ = _ruleEvaluator.EvaluateRuleInJailAsync(
                        rule,
                        utterance: "__warmup_precompile__",
                        timeoutMs: 250,
                        ct: ct).AsTask();
                }
            }

            Volatile.Write(ref ctx.Hydrated, 1);
        }
        finally
        {
            ctx.HydrationGate.Release();
        }
    }

    /// <summary>
    /// Enters the cognitive arena from <paramref name="compassEmbeddings"/> (multi-model parallel centroid) + optional lexical query,
    /// wakes Top-K sensory seed nodes from <see cref="IBrainVectorStore"/>, runs 3-hop sparse resonance, and emits a throttled UI delta.
    /// </summary>
    public async ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(
        BrainId brain,
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        bool learnHebbian = true,
        int topKSpotlight = 8,
        ContextNode? contextRay = null,
        bool forceVizPublish = false,
        CancellationToken ct = default)
    {
        await EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var ctx = ContextFor(brain);
        var arena = ctx.Arena;
        var centroid = ResonanceArena.ComputeParallelCentroid(compassEmbeddings, targetDimensions: 0, aligner: _aligner);
        var seeds = new List<(string NodeId, float Activation)>();

        if (_vectorStore is not null && (centroid.Length > 0 || !string.IsNullOrWhiteSpace(lexicalQuery)))
        {
            var hits = await _vectorStore.SearchTopKAsync(
                brain,
                collection: null,
                centroid,
                lexicalQuery,
                filter: null,
                topK: topKSpotlight,
                ct).ConfigureAwait(false);
            foreach (var h in hits)
            {
                seeds.Add((h.EntryId, (float)Math.Clamp(h.Score, 0.25, 1.0)));
            }
        }

        if (extraSeeds is not null)
        {
            seeds.AddRange(extraSeeds);
        }

        ResonanceWaveResult wave;
        lock (arena)
        {
            if (contextRay is not null && seeds.Count > 0)
            {
                _ = arena.BindContextRay(contextRay, seeds.Select(static s => s.NodeId).Distinct(StringComparer.Ordinal), rayWeight: 0.68f);
                seeds.Add((contextRay.ContextId, 0.90f));
            }

            wave = arena.Propagate(seeds, learnHebbian, computeFractalDimension: learnHebbian);
        }

        TryPublishVizDelta(brain, ctx, wave, force: forceVizPublish);
        return wave;
    }

    /// <summary>
    /// Evaluates the System-1 Decision Gate <c>G(W)</c>: runs 3-hop resonance, verifies pattern cohesion, runner-up margin,
    /// <c>-1.0f</c> active inhibition veto, and counterfactual rule verification score, and executes the winning pure C#
    /// <see cref="RuleExpression"/> inside <c>IntoChat.OS.Sandbox</c> (&lt; 15 ms, 0 LLM tokens).
    /// </summary>
    public async ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(
        BrainId brain,
        string utterance,
        IReadOnlyList<float[]> compassEmbeddings,
        ContextNode? contextRay = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var ctx = ContextFor(brain);

        // Extract deterministic concept tokens + any matching Override triggers so 1-turn overrides and promoted rules resonate
        var conceptSeeds = ExtractSalientConceptSeeds(ctx, utterance);
        var utteranceConceptSet = conceptSeeds.Select(static s => s.NodeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (extraSeeds is not null)
        {
            conceptSeeds.AddRange(extraSeeds);
        }

        var wave = await ResonateFromSensoryInputAsync(
            brain,
            compassEmbeddings,
            lexicalQuery: utterance,
            extraSeeds: conceptSeeds,
            learnHebbian: false,
            topKSpotlight: 10,
            contextRay: contextRay,
            forceVizPublish: true,
            ct: ct).ConfigureAwait(false);

        List<(RuleExpression Rule, float Activation, float Cohesion, float Inhibition)> candidates = [];
        lock (ctx.Arena)
        {
            var activeMap = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);
            foreach (var rule in ctx.Arena.Rules.Values)
            {
                if (rule.VerificationScore < DefaultGateMinVerificationScore)
                {
                    continue;
                }

                var netInhibition = ctx.Arena.ComputeNetInhibition(rule.RuleId, wave.ActiveNodes);
                if (ctx.OverrideTriggers.Any(ov =>
                        ov.InhibitedRules.Contains(rule.RuleId, StringComparer.Ordinal)
                        && ov.TriggerConcepts.Any(utteranceConceptSet.Contains)))
                {
                    netInhibition = Math.Min(netInhibition, -1.0f);
                }

                if (netInhibition <= -0.15f)
                {
                    continue;
                }

                activeMap.TryGetValue(rule.RuleId, out var directAct);
                var governed = ctx.Arena.GetGovernedNodesForRule(rule.RuleId);
                var activeGovCount = 0;
                var govSum = 0f;
                foreach (var g in governed)
                {
                    if (activeMap.TryGetValue(g, out var gAct) && gAct > 0f)
                    {
                        govSum += gAct;
                        activeGovCount++;
                    }
                }

                var govMeanAll = governed.Count == 0 ? 0f : govSum / governed.Count;
                var govPeakTriggered = activeGovCount == 0 ? 0f : govSum / activeGovCount * MathF.Min(1f, 0.65f + 0.35f * activeGovCount / Math.Max(1, governed.Count));
                var govHits = Math.Max(govMeanAll, govPeakTriggered);
                var effectiveAct = Math.Max(directAct, govHits) + netInhibition;
                if (effectiveAct < ctx.Arena.Parameters.ActivationThreshold)
                {
                    continue;
                }

                var matchingPattern = wave.Patterns.FirstOrDefault(p => p.NodeIds.Contains(rule.RuleId, StringComparer.Ordinal))
                    ?? wave.Patterns.OrderByDescending(static p => p.InternalCohesion).FirstOrDefault();
                var cohesion = Math.Max(matchingPattern?.InternalCohesion ?? 0f, govHits);
                candidates.Add((rule, effectiveAct, cohesion, netInhibition));
            }
        }

        if (candidates.Count == 0)
        {
            var (pbBlock, pbTools) = ResolveResonantPlaybookContext(ctx, wave, utterance);
            sw.Stop();
            return new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], sw.Elapsed.TotalMilliseconds, wave, pbBlock, pbTools);
        }

        var ordered = candidates.OrderByDescending(static c => c.Activation * (0.5f + c.Cohesion)).ToArray();
        var (winner, winAct, winCohesion, winInhib) = ordered[0];
        var runnerUpAct = ordered.Length > 1 ? ordered[1].Activation : 0f;
        var margin = ordered.Length > 1 ? winAct - runnerUpAct : winAct;

        if (winCohesion < DefaultGateMinCohesion || (ordered.Length > 1 && margin < DefaultGateRunnerUpMargin))
        {
            var (pbBlock, pbTools) = ResolveResonantPlaybookContext(ctx, wave, utterance);
            sw.Stop();
            return new SystemOneGateDecision(false, null, winner.RuleId, winCohesion, margin, winInhib, null, [], sw.Elapsed.TotalMilliseconds, wave, pbBlock, pbTools);
        }

        var frontierDict = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);
        var eval = await _ruleEvaluator.EvaluateRuleInJailAsync(
            winner,
            utterance: utterance,
            activeFrontier: frontierDict,
            timeoutMs: 75,
            ct: ct).ConfigureAwait(false);

        sw.Stop();
        var elapsedMs = sw.Elapsed.TotalMilliseconds;

        if (!eval.Succeeded || eval.Abstained)
        {
            var (pbBlock, pbTools) = ResolveResonantPlaybookContext(ctx, wave, utterance);
            return new SystemOneGateDecision(false, null, winner.RuleId, winCohesion, margin, winInhib, null, [], elapsedMs, wave, pbBlock, pbTools);
        }

        ctx.LastFastPathLatencyMs = elapsedMs;
        Interlocked.Increment(ref ctx.System1FastPathHits);
        // Reinforce winning pathway softly
        lock (ctx.Arena)
        {
            _ = ctx.Arena.Propagate([(winner.RuleId, 0.95f)], learnHebbian: true);
        }

        TryPublishVizDelta(brain, ctx, wave, force: true);
        return new SystemOneGateDecision(
            HitFastPath: true,
            WinningPatternId: wave.Patterns.FirstOrDefault()?.PatternId,
            WinningRuleId: winner.RuleId,
            PatternCohesion: winCohesion,
            RunnerUpMargin: margin,
            NetInhibition: winInhib,
            GroundedReplyText: eval.ResponseText ?? TrimJsonQuotes(eval.ResultValueJson),
            PlannedCalls: eval.PlannedCalls,
            ElapsedMilliseconds: elapsedMs,
            Wave: wave);
    }

    /// <summary>
    /// Records a settled System-2 teacher turn (or explicit user override):
    /// 1. Deduplicates payload via CAS SHA-256 + temporal <see cref="ContextNode"/> ray.
    /// 2. Detects explicit user corrections ("override", "never ...", "forget previous rule") and wires <c>-1.0f</c> inhibitory synapses in 1 turn.
    /// 3. Wires co-activation synapses across concepts + executed tools and buffers the episode trace for counterfactual Sleep promotion.
    /// </summary>
    public async ValueTask RecordSystemTwoEpisodeAsync(
        BrainId brain,
        string runId,
        string utterance,
        string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding,
        string modality = "chat",
        string environmentAnchor = "conversations/main",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return;
        }

        await EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var ctx = ContextFor(brain);
        Interlocked.Increment(ref ctx.System2Escalations);
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var alignedVec = canonicalEmbedding.Length == _aligner.TargetDimensions
            ? canonicalEmbedding
            : _aligner.Project(modelId: null, canonicalEmbedding);

        // 1. Content-addressed shared payload node ("Shared Sunset" invariant: identical content -> 1 CAS node + M ContextRays)
        string contentCid;
        if (_casStore is not null)
        {
            var sha = await _casStore.PutContentAsync(brain, Encoding.UTF8.GetBytes(utterance.Trim()), ct).ConfigureAwait(false);
            contentCid = $"cas:{sha[..16]}";
        }
        else
        {
            var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(utterance.Trim())));
            contentCid = $"cas:{sha[..16]}";
        }

        var concepts = ExtractConceptNodeIds(utterance, toolCalls);
        concepts.Add(contentCid);

        // 2. Index sensory entry into unified SlabBrainVectorStore
        if (_vectorStore is not null && alignedVec.Length > 0)
        {
            await _vectorStore.UpsertBatchAsync(
            brain,
            "gi_episodes",
            [
                new VectorCompassEntry(
                        contentCid,
                        "episode_anchor",
                        utterance.Length <= 80 ? utterance : utterance[..80],
                        utterance,
                        alignedVec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["runId"] = runId,
                            ["tools"] = string.Join(',', toolCalls.Select(static t => t.ToolName)),
                        }),
                    .. concepts
                        .Where(static c => c.StartsWith("concept:", StringComparison.Ordinal))
                        .Take(6)
                        .Select(c => new VectorCompassEntry(
                            c,
                            "concept",
                            c["concept:".Length..],
                            utterance,
                            alignedVec,
                            nowMs)),
            ],
            ct).ConfigureAwait(false);
        }

        // 3. Detect explicit user override / correction -> 1-turn non-destructive -1.0f inhibitory edge
        if (IsExplicitUserOverride(utterance))
        {
            await ApplyImmediateInhibitoryOverrideAsync(brain, ctx, utterance, alignedVec, nowMs, ct).ConfigureAwait(false);
            return;
        }

        var contextRay = new ContextNode($"ctx:{runId}:{nowMs}", nowMs, modality, environmentAnchor);
        lock (ctx.Arena)
        {
            _ = ctx.Arena.BindContextRay(contextRay, concepts, rayWeight: 0.70f);
            var seeds = concepts.Select(static c => (c, 0.90f)).ToArray();
            _ = ctx.Arena.Propagate(seeds, learnHebbian: true);
        }

        var trace = new CognitiveEpisodeTrace(
            EpisodeId: runId,
            Utterance: utterance.Trim(),
            ReplyText: replyText?.Trim() ?? string.Empty,
            ToolCalls: toolCalls,
            ActiveConceptIds: [.. concepts],
            CanonicalEmbedding: alignedVec,
            TimestampUnixMs: nowMs);
        ctx.RecordEpisode(trace);

        if (_vectorStore is not null && alignedVec.Length > 0)
        {
            var journalWire = new PersistedEpisodeJournalWire(
                trace.EpisodeId,
                trace.Utterance,
                trace.ReplyText,
                [.. toolCalls.Select(static t => new PersistedToolCallWire(t.ToolName, t.ArgumentsJson, t.ResultJson))],
                [.. trace.ActiveConceptIds],
                trace.CanonicalEmbedding,
                trace.TimestampUnixMs);
            var serializedTrace = JsonSerializer.Serialize(journalWire, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire);
            await _vectorStore.UpsertBatchAsync(
                brain,
                "gi_episode_journal",
                [
                    new VectorCompassEntry(
                        $"ep:{runId}",
                        "episode_journal",
                        trace.Utterance.Length <= 80 ? trace.Utterance : trace.Utterance[..80],
                        trace.Utterance,
                        alignedVec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["episodeTraceJson"] = serializedTrace,
                        }),
                ],
                ct).ConfigureAwait(false);
        }

        if (_csrStore is not null)
        {
            await _csrStore.SaveArenaSnapshotAsync(brain, ctx.Arena, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Autonomous "Sleep" Consolidation Cycle:
    /// 1. Compacts flat CSR arena (materializing lazy decay &amp; row budgets) and compacts <see cref="SlabBrainVectorStore"/> WAL.
    /// 2. Synthesizes candidate 5-15 LOC pure C# <see cref="RuleExpression"/>s from recurring episode clusters (<c>K &gt;= 2</c>) via deterministic AST slot-induction (or optional Teacher delegate).
    /// 3. Executes the **Counterfactual Positive + 32-Foil Replay Gate** in <c>IntoChat.OS.Sandbox</c> (100% positive recall, 100% foil abstention) — rejecting poisoned/hallucinated rules.
    /// 4. Promotes verified rules to Level <c>N+1</c>, flushes Graph A (<c>RelateDB</c>), and commits a FastCDC Content-Addressed Merkle DAG snapshot.
    /// </summary>
    public async ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(
        BrainId brain,
        int minClusterEpisodes = 2,
        Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null,
        IReadOnlyList<RuleExpression>? externalCandidateRules = null,
        CancellationToken ct = default)
    {
        await EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var ctx = ContextFor(brain);
        var arena = ctx.Arena;

        int prunedEdges;
        lock (arena)
        {
            prunedEdges = arena.CompactCsr(materializeDecay: true);
        }

        if (_vectorStore is SlabBrainVectorStore slab)
        {
            await slab.CompactSlabAsync(brain, ct).ConfigureAwait(false);
        }

        var episodes = ctx.SnapshotEpisodes();
        var promotedRules = new List<RuleExpression>();
        var rejectedRules = 0;

        // 1. Evaluate any externally proposed / teacher-proposed candidate rules against the counterfactual foil gate
        if (externalCandidateRules is not null)
        {
            foreach (var candidate in externalCandidateRules)
            {
                var verified = await VerifyCandidateRuleCounterfactuallyAsync(candidate, episodes, positiveCluster: [], requirePositiveMatches: false, ct).ConfigureAwait(false);
                if (verified.Passed)
                {
                    var promoted = candidate with { CompiledSha256 = verified.CompiledSha256, VerificationScore = 1.0f };
                    lock (arena)
                    {
                        arena.RegisterRuleNode(promoted, arena.ConsolidatedPatterns.FirstOrDefault()?.NodeIds ?? ["concept:root"]);
                    }

                    promotedRules.Add(promoted);
                }
                else
                {
                    Interlocked.Increment(ref ctx.RejectedPoisonedRules);
                    rejectedRules++;
                }
            }
        }

        // 2. Group settled System-2 episodes by canonical capability signature (or semantic cluster for pure factual Q&A)
        var groups = GroupEpisodesIntoCandidateClusters(episodes, minClusterEpisodes);
        foreach (var cluster in groups)
        {
            var clusterSig = ComputeClusterSignature(cluster);
            if (ctx.PromotedClusterSignatures.ContainsKey(clusterSig))
            {
                continue;
            }

            var foils = episodes.Where(e => !cluster.Any(c => string.Equals(c.EpisodeId, e.EpisodeId, StringComparison.Ordinal))).Take(32).ToArray();
            var candidate = SynthesizeDeterministicAstRule(cluster, clusterSig, foils);
            if (candidate is null && optionalTeacherSynthesizer is not null)
            {
                var teacherCSharp = await optionalTeacherSynthesizer(cluster, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(teacherCSharp))
                {
                    candidate = new RuleExpression(
                        $"rule:L1:{clusterSig}",
                        teacherCSharp,
                        Seed: cluster.Count,
                        ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal),
                        Score: 0.92f,
                        HierarchyLevel: 1);
                }
            }

            if (candidate is null)
            {
                continue;
            }

            var verification = await VerifyCandidateRuleCounterfactuallyAsync(candidate, foils, cluster, requirePositiveMatches: true, ct).ConfigureAwait(false);
            if (!verification.Passed)
            {
                Interlocked.Increment(ref ctx.RejectedPoisonedRules);
                rejectedRules++;
                continue;
            }

            var finalRule = candidate with
            {
                CompiledSha256 = verification.CompiledSha256,
                VerificationScore = verification.Score,
                HierarchyLevel = Math.Max(1, candidate.HierarchyLevel),
            };

            var governedNodes = cluster
                .SelectMany(static c => c.ActiveConceptIds)
                .Where(static id => !id.StartsWith("cas:", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            lock (arena)
            {
                arena.RegisterRuleNode(finalRule, governedNodes);
            }

            ctx.PromotedClusterSignatures[clusterSig] = finalRule.RuleId;
            promotedRules.Add(finalRule);
        }

        // 3. Flush Graph A durable associative lineage + save AEAD graphb.csr + commit FastCDC Merkle DAG
        var promotedAbstractions = await ConsolidateToLongTermGraphAsync(brain, minPromotionCohesion: 0.35f, ct).ConfigureAwait(false);
        var commit = await CommitConsciousnessMerkleSnapshotAsync(brain, ctx, promotedRules.Count, ct).ConfigureAwait(false);

        if (_csrStore is not null)
        {
            await _csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }

        return new SleepConsolidationReport(
            PrunedSynapses: prunedEdges,
            PromotedAbstractions: promotedAbstractions,
            PromotedExecutableRules: promotedRules.Count,
            RejectedCandidateRules: rejectedRules,
            CommitCid: commit?.CommitCid);
    }

    /// <summary>Restores Graph B consciousness state to any historical FastCDC Merkle DAG commit CID.</summary>
    public async ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default)
    {
        if (_casStore is null || string.IsNullOrWhiteSpace(commitCid))
        {
            return false;
        }

        var ctx = ContextFor(brain);
        if (!ctx.CommitsByCid.TryGetValue(commitCid, out var commit))
        {
            return false;
        }

        using var assembled = new MemoryStream();
        foreach (var shardCid in commit.ShardCids)
        {
            var shardBytes = await _casStore.GetShardAsync(shardCid, ct).ConfigureAwait(false);
            if (shardBytes is null)
            {
                return false;
            }

            assembled.Write(shardBytes, 0, shardBytes.Length);
        }

        var rawCsr = assembled.ToArray();
        lock (ctx.Arena)
        {
            ctx.Arena.HydrateFromCsrBinary(rawCsr);
            ctx.Arena.LastMerkleCommitCid = commitCid;
        }

        if (_csrStore is not null)
        {
            await _csrStore.SaveArenaSnapshotAsync(brain, ctx.Arena, ct).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Exports portable, privacy-preserving Level &gt;= 1 promoted <see cref="RuleExpression"/>s (zero raw private transcripts) for `:7443` Mesh transfer.</summary>
    public PromotedSkillMeshBundle ExportPromotedSkillBundle(BrainId brain)
    {
        var ctx = ContextFor(brain);
        lock (ctx.Arena)
        {
            var rules = ctx.Arena.Rules.Values
                .Where(static r => r.VerificationScore >= DefaultGateMinVerificationScore)
                .Select(r => new PortableRuleDescriptor(r, [.. ctx.Arena.GetGovernedNodesForRule(r.RuleId).Where(static n => !n.StartsWith("cas:", StringComparison.Ordinal) && !n.StartsWith("ctx:", StringComparison.Ordinal))]))
                .ToArray();
            return new PromotedSkillMeshBundle(NormalizeBrainId(brain), _clock.GetUtcNow().ToUnixTimeMilliseconds(), rules);
        }
    }

    /// <summary>Imports &amp; re-verifies a peer Jarvis's promoted skill bundle inside the local jailed sandbox before mounting into Graph B.</summary>
    public async ValueTask<int> ImportPromotedSkillBundleAsync(BrainId targetBrain, PromotedSkillMeshBundle bundle, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        await EnsureHydratedAsync(targetBrain, ct).ConfigureAwait(false);
        var ctx = ContextFor(targetBrain);
        var imported = 0;

        foreach (var item in bundle.Rules)
        {
            var (valid, sha, _) = await _ruleEvaluator.ValidateAndCompileAsync(item.Rule, ct).ConfigureAwait(false);
            if (!valid)
            {
                Interlocked.Increment(ref ctx.RejectedPoisonedRules);
                continue;
            }

            var verifiedRule = item.Rule with { CompiledSha256 = sha };
            lock (ctx.Arena)
            {
                ctx.Arena.RegisterRuleNode(verifiedRule, item.ConceptAnchors);
            }

            imported++;
        }

        return imported;
    }

    /// <summary>Computes the live Tier-4 Jarvis Readiness Scorecard for CLI &amp; 3D Observatory HUD.</summary>
    public JarvisReadinessScorecard GetReadinessScorecard(BrainId brain)
    {
        var ctx = ContextFor(brain);
        var s1 = Interlocked.Read(ref ctx.System1FastPathHits);
        var s2 = Interlocked.Read(ref ctx.System2Escalations);
        var totalTurns = s1 + s2;
        var offloadPct = totalTurns == 0 ? 0.0 : 100.0 * s1 / totalTurns;

        int nodeCount, edgeCount, patternCount, ruleCount;
        double fractalDim;
        string? headCommit;
        int csrBytes;
        lock (ctx.Arena)
        {
            nodeCount = ctx.Arena.NodeCount;
            edgeCount = ctx.Arena.TotalEdgeCount;
            patternCount = ctx.Arena.ConsolidatedPatterns.Count;
            ruleCount = ctx.Arena.Rules.Count;
            fractalDim = nodeCount <= 512 ? ctx.Arena.ComputeBoxCountingFractalDimension() : ctx.Arena.EstimateSampledFractalDimension();
            headCommit = ctx.Arena.LastMerkleCommitCid;
            csrBytes = (nodeCount * 36) + (edgeCount * 16) + (ruleCount * 256);
        }

        var epCount = Math.Max(1, ctx.TotalEpisodesRecorded);
        return new JarvisReadinessScorecard(
            BrainId: NormalizeBrainId(brain),
            CurrentTick: ctx.Arena.CurrentTick,
            NodeCount: nodeCount,
            EdgeCount: edgeCount,
            ConsolidatedPatternCount: patternCount,
            PromotedRuleCount: ruleCount,
            RejectedPoisonedRuleCount: (int)Interlocked.Read(ref ctx.RejectedPoisonedRules),
            System1FastPathHits: s1,
            System2TeacherEscalations: s2,
            System1OffloadPercent: offloadPct,
            FractalDimension: fractalDim,
            LastFastPathLatencyMs: ctx.LastFastPathLatencyMs,
            HeadMerkleCommitCid: headCommit,
            BytesPerEpisodeCompressionRatio: (double)csrBytes / epCount);
    }

    /// <summary>
    /// Consolidates strengthened Graph B working synapses and recurring <see cref="StablePattern"/> components
    /// into durable Graph A (<see cref="IBrainGraphStore"/>) and promotes high-cohesion patterns to Level <c>N+1</c>.
    /// </summary>
    public async ValueTask<int> ConsolidateToLongTermGraphAsync(
        BrainId brain,
        float minPromotionCohesion = 0.35f,
        CancellationToken ct = default)
    {
        var arena = ArenaFor(brain);
        List<GraphNodeRecord> nodes = [];
        List<GraphEdgeRecord> edges = [];
        var promotedCount = 0;
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();

        lock (arena)
        {
            foreach (var pattern in arena.ConsolidatedPatterns.ToArray())
            {
                if (pattern.InternalCohesion >= minPromotionCohesion && pattern.HierarchyLevel == 0)
                {
                    var promotedId = arena.PromotePatternToHigherLevel(pattern);
                    nodes.Add(new GraphNodeRecord(
                        promotedId,
                        ["Abstraction"],
                        new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["patternId"] = pattern.PatternId,
                            ["level"] = pattern.HierarchyLevel + 1,
                            ["cohesion"] = (double)pattern.InternalCohesion,
                        }));
                    promotedCount++;
                }
            }

            foreach (var (from, to, weight, coAct) in arena.SnapshotEdges(maxEdges: 65536))
            {
                if (MathF.Abs(weight) < 0.05f)
                {
                    continue;
                }

                var relType = weight < 0f ? "INHIBITS" : "RESONATES_WITH";
                edges.Add(new GraphEdgeRecord(
                    from,
                    to,
                    relType,
                    weight,
                    nowMs,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["coActivations"] = coAct }));
            }
        }

        if (_graphStore is not null && (nodes.Count > 0 || edges.Count > 0))
        {
            await _graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
        }

        return promotedCount;
    }

    private async ValueTask ApplyImmediateInhibitoryOverrideAsync(
        BrainId brain,
        BrainCognitiveContext ctx,
        string overrideUtterance,
        float[] overrideEmbedding,
        long nowMs,
        CancellationToken ct)
    {
        var tokens = ExtractKeywords(overrideUtterance);
        var overrideCtxId = $"override:{nowMs}";

        // Identify matching promoted rules or concepts whose governed vocabulary overlaps the user's override topic
        var inhibitedTargets = new List<string>();
        string[] finalTriggers;
        string[] finalInhibited;
        lock (ctx.Arena)
        {
            _ = ctx.Arena.EnsureNode(overrideCtxId, ResonanceNodeKind.ContextRay, timestampUnixMs: nowMs, modality: "override", anchor: overrideUtterance);

            foreach (var (ruleId, rule) in ctx.Arena.Rules)
            {
                var governed = ctx.Arena.GetGovernedNodesForRule(ruleId);
                if (governed.Any(g => tokens.Any(t => g.Contains(t, StringComparison.OrdinalIgnoreCase)))
                    || tokens.Any(t => rule.CSharpExpressionSource.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    inhibitedTargets.Add(ruleId);
                }
            }

            // Wire -1.0f INHIBITS edge from novel conditional qualifier tokens (e.g. "concept:sunday", "concept:friday", "concept:prod")
            // when present, or from the rule's own domain concepts when the user issues an unconditional override!
            var governedConcepts = inhibitedTargets
                .SelectMany(ctx.Arena.GetGovernedNodesForRule)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var specificConditions = tokens.Where(static t => !IsGenericOverrideVerb(t)).ToArray();
            var novelConditionQualifiers = specificConditions
                .Where(t => !governedConcepts.Contains($"concept:{t}"))
                .ToArray();
            var effectiveConditions = novelConditionQualifiers.Length > 0 ? novelConditionQualifiers : specificConditions;
            var triggerConcepts = effectiveConditions.Length > 0
                ? effectiveConditions.Select(static t => $"concept:{t}").ToArray()
                : ["concept:global_override"];

            foreach (var trig in triggerConcepts)
            {
                _ = ctx.Arena.EnsureNode(trig, ResonanceNodeKind.Concept);
                ctx.Arena.UpsertSynapse(trig, overrideCtxId, 0.95f);
                foreach (var target in inhibitedTargets)
                {
                    ctx.Arena.InhibitNode(trig, target, -1.0f);
                    ctx.Arena.InhibitNode(overrideCtxId, target, -1.0f);
                }
            }

            finalTriggers = triggerConcepts;
            finalInhibited = [.. inhibitedTargets];
            ctx.OverrideTriggers.Add((finalTriggers, finalInhibited, overrideUtterance));
        }

        if (_vectorStore is not null)
        {
            var vec = overrideEmbedding.Length > 0 ? overrideEmbedding : HybridMemoryEmbedder.LocalDeterministicEmbed(overrideUtterance);
            var ovWire = new PersistedOverrideTriggerWire(overrideCtxId, finalTriggers, finalInhibited, overrideUtterance, nowMs);
            var ovJson = JsonSerializer.Serialize(ovWire, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire);
            await _vectorStore.UpsertBatchAsync(
                brain,
                "gi_overrides",
                [
                    new VectorCompassEntry(
                        overrideCtxId,
                        "override_trigger",
                        overrideUtterance.Length <= 80 ? overrideUtterance : overrideUtterance[..80],
                        overrideUtterance,
                        vec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["overrideJson"] = ovJson,
                        }),
                ],
                ct).ConfigureAwait(false);
        }

        if (_csrStore is not null)
        {
            await _csrStore.SaveArenaSnapshotAsync(brain, ctx.Arena, ct).ConfigureAwait(false);
        }

        if (_graphStore is not null && inhibitedTargets.Count > 0)
        {
            var edges = inhibitedTargets
                .Select(t => new GraphEdgeRecord(overrideCtxId, t, "INHIBITS", -1.0f, nowMs))
                .ToArray();
            await _graphStore.UpsertGraphBatchAsync(
                brain,
                [new GraphNodeRecord(overrideCtxId, ["ContextRay", "Override"], new Dictionary<string, object?> { ["text"] = overrideUtterance })],
                edges,
                ct).ConfigureAwait(false);
        }
    }

    private async ValueTask<(bool Passed, string CompiledSha256, float Score)> VerifyCandidateRuleCounterfactuallyAsync(
        RuleExpression candidate,
        IReadOnlyList<CognitiveEpisodeTrace> foils,
        IReadOnlyList<CognitiveEpisodeTrace> positiveCluster,
        bool requirePositiveMatches,
        CancellationToken ct)
    {
        var (valid, sha, _) = await _ruleEvaluator.ValidateAndCompileAsync(candidate, ct).ConfigureAwait(false);
        if (!valid || string.IsNullOrEmpty(sha))
        {
            return (false, string.Empty, 0f);
        }

        // 1. Positive Verification: must succeed, NOT abstain, and reproduce exact tool names & canonical JSON arguments on 100% of positive episodes!
        if (requirePositiveMatches)
        {
            if (positiveCluster.Count == 0)
            {
                return (false, sha, 0f);
            }

            foreach (var ep in positiveCluster)
            {
                var frontier = ep.ActiveConceptIds.ToDictionary(static id => id, static _ => 0.85f, StringComparer.Ordinal);
                var res = await _ruleEvaluator.EvaluateRuleInJailAsync(candidate, ep.Utterance, frontier, timeoutMs: 50, ct: ct).ConfigureAwait(false);
                if (!res.Succeeded || res.Abstained)
                {
                    return (false, sha, 0f);
                }

                if (ep.ToolCalls.Count != res.PlannedCalls.Length)
                {
                    return (false, sha, 0f);
                }

                var simulatedOutputs = new List<Dictionary<string, string>>(ep.ToolCalls.Count);
                for (var i = 0; i < ep.ToolCalls.Count; i++)
                {
                    var resolvedPlannedArgs = ResolveStepDataflowPlaceholders(res.PlannedCalls[i].ArgumentsJson, simulatedOutputs, escapeForJson: true);
                    if (!string.Equals(ep.ToolCalls[i].ToolName, res.PlannedCalls[i].ToolOrContractName, StringComparison.Ordinal)
                        || !JsonStructurallyEqual(ep.ToolCalls[i].ArgumentsJson, resolvedPlannedArgs))
                    {
                        return (false, sha, 0f);
                    }

                    simulatedOutputs.Add(ExtractFlatJsonResultFields(ep.ToolCalls[i].ResultJson));
                }
            }
        }

        // 2. Counterfactual 32-Foil Verification: must ABSTAIN on 100% of historical episodes belonging to different tools/outcomes!
        foreach (var foil in foils.Take(32))
        {
            var frontier = foil.ActiveConceptIds.ToDictionary(static id => id, static _ => 0.85f, StringComparer.Ordinal);
            var res = await _ruleEvaluator.EvaluateRuleInJailAsync(candidate, foil.Utterance, frontier, timeoutMs: 50, ct: ct).ConfigureAwait(false);
            if (!res.Succeeded)
            {
                return (false, sha, 0f);
            }

            if (!res.Abstained)
            {
                // Foil hijacked! Reject candidate rule to prevent System-1 graph poisoning.
                return (false, sha, 0f);
            }
        }

        // 3. Synthetic Out-of-Domain Noise Foil Check (ensures unconditional rules like `return Reply("hacked");` are always rejected even when history is small!)
        var syntheticFoils = new[]
        {
            "What is the boiling temperature of salted pasta water at sea level?",
            "Calculate the eigenvalue spectrum of a 4-regular Petersen graph.",
            "Remind me to buy organic coffee beans tomorrow evening.",
        };
        foreach (var noise in syntheticFoils)
        {
            var res = await _ruleEvaluator.EvaluateRuleInJailAsync(candidate, noise, new Dictionary<string, float>(), timeoutMs: 50, ct: ct).ConfigureAwait(false);
            if (!res.Abstained)
            {
                return (false, sha, 0f);
            }
        }

        return (true, sha, 1.0f);
    }

    private static List<List<CognitiveEpisodeTrace>> GroupEpisodesIntoCandidateClusters(
        IReadOnlyList<CognitiveEpisodeTrace> episodes,
        int minClusterSize)
    {
        var clusters = new List<List<CognitiveEpisodeTrace>>();

        // 1. Tool-invocation episodes grouped by exact tool sequence + argument key schema
        var toolEps = episodes.Where(static e => e.ToolCalls.Count > 0).ToArray();
        foreach (var grp in toolEps.GroupBy(BuildToolSchemaSignature, StringComparer.Ordinal))
        {
            var list = grp.ToList();
            if (list.Count >= minClusterSize)
            {
                clusters.Add(list);
            }
        }

        // 2. Pure factual / direct-reply episodes grouped by high cosine similarity (>= 0.72) & shared reply structure
        var factEps = episodes.Where(static e => e.ToolCalls.Count == 0 && !string.IsNullOrWhiteSpace(e.ReplyText)).ToList();
        var assigned = new bool[factEps.Count];
        for (var i = 0; i < factEps.Count; i++)
        {
            if (assigned[i]) { continue; }
            var bucket = new List<CognitiveEpisodeTrace> { factEps[i] };
            assigned[i] = true;
            for (var j = i + 1; j < factEps.Count; j++)
            {
                if (assigned[j]) { continue; }
                var sim = ResonanceArena.CosineSimilarity(factEps[i].CanonicalEmbedding, factEps[j].CanonicalEmbedding);
                if (sim >= 0.70f || string.Equals(factEps[i].ReplyText, factEps[j].ReplyText, StringComparison.OrdinalIgnoreCase))
                {
                    bucket.Add(factEps[j]);
                    assigned[j] = true;
                }
            }

            if (bucket.Count >= minClusterSize)
            {
                clusters.Add(bucket);
            }
        }

        return clusters;
    }

    /// <summary>
    /// Deterministic AST Slot-Induction Compiler (0 LLM required during Sleep!):
    /// Diffs canonical JSON tool arguments across <paramref name="cluster"/> against utterance tokens, separates
    /// invariant parameters from parametric slots, extracts domain anchor keywords for out-of-domain abstention,
    /// and emits a pure 5-12 LOC C# <see cref="RuleExpression"/> verified by Roslyn + 32-foil replay.
    /// </summary>
    private static RuleExpression? SynthesizeDeterministicAstRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        IReadOnlyList<CognitiveEpisodeTrace> foils)
    {
        if (cluster.Count == 0)
        {
            return null;
        }

        var first = cluster[0];
        var anchorWords = ExtractClusterIntentAnchors(cluster, foils);
        if (anchorWords.Length == 0)
        {
            return null;
        }

        var bindings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["anchors"] = string.Join('|', anchorWords),
        };

        // Case A: Factual / zero-tool deterministic answer cluster
        if (first.ToolCalls.Count == 0)
        {
            if (!cluster.All(c => string.Equals(c.ReplyText, first.ReplyText, StringComparison.Ordinal)))
            {
                return null;
            }

            bindings["reply"] = first.ReplyText;
            bindings["__synthesized_tool"] = string.Empty;
            bindings["__synthesized_args_template"] = "{}";
            bindings["__synthesized_reply_template"] = first.ReplyText;
            bindings["__slot_count"] = "0";

            const string csharpFact = """
                var anchors = ctx["anchors"].Split('|');
                if (!anchors.Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
                return Reply(ctx["reply"]);
                """;
            return new RuleExpression($"rule:fact:{clusterSig}", csharpFact, cluster.Count, bindings, Score: 0.94f, HierarchyLevel: 1);
        }

        // Case B: Single-tool or multi-tool parameterized workflow induction
        if (first.ToolCalls.Count == 1)
        {
            var toolName = first.ToolCalls[0].ToolName;
            var parsedArgs = cluster.Select(c => ParseFlatJsonArgs(c.ToolCalls[0].ArgumentsJson)).ToArray();
            if (parsedArgs.Any(static p => p is null))
            {
                return null;
            }

            var keys = parsedArgs[0]!.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
            var argsParts = new List<string>(keys.Length);
            var replyTemplate = BuildGroundedReplyTemplate(first.ReplyText, parsedArgs[0]!);
            var slotIdx = 0;

            foreach (var key in keys)
            {
                var distinctVals = parsedArgs.Select(p => p![key]).DistinctBy(static v => v.RawText, StringComparer.OrdinalIgnoreCase).ToArray();
                if (distinctVals.Length == 1 && !cluster.All(c => c.Utterance.Contains(distinctVals[0].RawText, StringComparison.OrdinalIgnoreCase)))
                {
                    // Constant parameter across all episodes in this pattern
                    argsParts.Add($"\"{EscapeCSharp(key)}\":{distinctVals[0].JsonLiteral}");
                }
                else
                {
                    // Parametric slot: verify every episode's value appears in its utterance and induce prefix/candidate extractor
                    if (!cluster.Select((ep, idx) => (ep, val: parsedArgs[idx]![key].RawText))
                        .All(pair => !string.IsNullOrWhiteSpace(pair.val) && pair.ep.Utterance.Contains(pair.val, StringComparison.OrdinalIgnoreCase)))
                    {
                        return null;
                    }

                    var slotRegex = InduceSlotRegex(cluster, [.. parsedArgs.Select(p => p![key].RawText)]);
                    var knownValues = string.Join('|', distinctVals.Select(static v => v.RawText));
                    bindings[$"__slot_{slotIdx}_regex"] = slotRegex;
                    bindings[$"__slot_{slotIdx}_candidates"] = knownValues;

                    var isNumericOrBool = parsedArgs[0]![key].IsRawLiteral;
                    argsParts.Add(isNumericOrBool
                        ? $"\"{EscapeCSharp(key)}\":{{SLOT_{slotIdx}}}"
                        : $"\"{EscapeCSharp(key)}\":\"{{SLOT_{slotIdx}}}\"");

                    // Replace concrete value in reply template with {SLOT_i}
                    var firstVal = parsedArgs[0]![key].RawText;
                    if (!string.IsNullOrWhiteSpace(firstVal) && replyTemplate.Contains(firstVal, StringComparison.OrdinalIgnoreCase))
                    {
                        replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(firstVal), $"{{SLOT_{slotIdx}}}", RegexOptions.IgnoreCase);
                    }

                    slotIdx++;
                }
            }

            var argsTemplate = "{" + string.Join(',', argsParts) + "}";
            bindings["tool"] = toolName;
            bindings["args_tpl"] = argsTemplate;
            bindings["reply_tpl"] = replyTemplate;
            bindings["__synthesized_tool"] = toolName;
            bindings["__synthesized_args_template"] = argsTemplate;
            bindings["__synthesized_reply_template"] = replyTemplate;
            bindings["__slot_count"] = slotIdx.ToString(CultureInfo.InvariantCulture);

            // Remove slot values (and sub-tokens of path/identifier slot values) from anchor words so unseen parametric values still match pure intent anchors!
            var allSlotVals = keys.SelectMany(k => parsedArgs.Select(p => p![k].RawText)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var slotSubTokens = allSlotVals.SelectMany(ExtractKeywords).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var cleanAnchors = anchorWords.Where(a => !allSlotVals.Contains(a) && !slotSubTokens.Contains(a)).ToArray();
            if (cleanAnchors.Length > 0)
            {
                bindings["anchors"] = string.Join('|', cleanAnchors);
            }

            var csharpTool = slotIdx == 0
                ? """
                  if (!ctx["anchors"].Split('|').Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
                  return Call(ctx["tool"], ctx["args_tpl"], ctx["reply_tpl"]);
                  """
                : """
                  if (!ctx["anchors"].Split('|').Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
                  var args = ctx["args_tpl"]; var rep = ctx["reply_tpl"];
                  for (var i = 0; i < int.Parse(ctx["__slot_count"], CultureInfo.InvariantCulture); i++) {
                      var m = Regex.Match(utterance, ctx[$"__slot_{i}_regex"], RegexOptions.IgnoreCase);
                      var v = m.Success ? m.Groups["val"].Value : ctx[$"__slot_{i}_candidates"].Split('|').FirstOrDefault(c => utterance.Contains(c, StringComparison.OrdinalIgnoreCase));
                      if (string.IsNullOrWhiteSpace(v)) return Abstain($"missing_slot_{i}");
                      args = args.Replace($"{{SLOT_{i}}}", JsonEscape(v)); rep = rep.Replace($"{{SLOT_{i}}}", v);
                  }
                  return Call(ctx["tool"], args, rep);
                  """;

            return new RuleExpression(
                $"rule:tool:{toolName}:{clusterSig}",
                csharpTool,
                Seed: cluster.Count,
                ContextBindings: bindings,
                Score: 0.95f,
                HierarchyLevel: 1,
                AllowedCapabilities: [toolName]);
        }

        // Case C: Multi-Step Workflow & Output-to-Input Dataflow Induction (2..6 chained tool calls!)
        if (first.ToolCalls.Count is >= 2 and <= 6 && cluster.All(c => c.ToolCalls.Count == first.ToolCalls.Count))
        {
            return SynthesizeMultiStepWorkflowRule(cluster, clusterSig, anchorWords, bindings);
        }

        return null;
    }

    private static RuleExpression? SynthesizeMultiStepWorkflowRule(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        string clusterSig,
        string[] anchorWords,
        Dictionary<string, string> bindings)
    {
        var stepCount = cluster[0].ToolCalls.Count;
        var parsedByEpisode = new Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>[cluster.Count][];
        var outputsByEpisode = new Dictionary<string, string>[cluster.Count][];

        for (var e = 0; e < cluster.Count; e++)
        {
            parsedByEpisode[e] = new Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>[stepCount];
            outputsByEpisode[e] = new Dictionary<string, string>[stepCount];
            for (var s = 0; s < stepCount; s++)
            {
                var parsed = ParseFlatJsonArgs(cluster[e].ToolCalls[s].ArgumentsJson);
                if (parsed is null)
                {
                    return null;
                }

                parsedByEpisode[e][s] = parsed;
                outputsByEpisode[e][s] = ExtractFlatJsonResultFields(cluster[e].ToolCalls[s].ResultJson);
            }
        }

        var slotIdx = 0;
        var allSlotWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var replyTemplate = string.IsNullOrWhiteSpace(cluster[0].ReplyText)
            ? $"Executed {stepCount}-step workflow."
            : cluster[0].ReplyText;
        var allowedTools = new List<string>(stepCount);

        for (var s = 0; s < stepCount; s++)
        {
            var toolName = cluster[0].ToolCalls[s].ToolName;
            if (!cluster.All(c => string.Equals(c.ToolCalls[s].ToolName, toolName, StringComparison.Ordinal)))
            {
                return null;
            }

            allowedTools.Add(toolName);
            var keys = parsedByEpisode[0][s].Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
            var stepParts = new List<string>(keys.Length);

            foreach (var key in keys)
            {
                var distinctVals = Enumerable.Range(0, cluster.Count)
                    .Select(e => parsedByEpisode[e][s][key])
                    .DistinctBy(static v => v.RawText, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                // 1. Check if this argument comes from an earlier step's JSON result field (dataflow: Step p.$.prop -> Step s.key!)
                string? matchedUpstreamPlaceholder = null;
                if (s > 0)
                {
                    for (var prev = s - 1; prev >= 0 && matchedUpstreamPlaceholder is null; prev--)
                    {
                        var candidateProps = outputsByEpisode[0][prev].Keys;
                        foreach (var propName in candidateProps)
                        {
                            var matchesAll = true;
                            for (var e = 0; e < cluster.Count; e++)
                            {
                                var argRaw = parsedByEpisode[e][s][key].RawText;
                                if (string.IsNullOrWhiteSpace(argRaw)
                                    || !outputsByEpisode[e][prev].TryGetValue(propName, out var outVal)
                                    || !string.Equals(argRaw, outVal, StringComparison.OrdinalIgnoreCase))
                                {
                                    matchesAll = false;
                                    break;
                                }
                            }

                            // Only treat as upstream dataflow when the value did NOT come directly from the user utterance (or varies across runs from tool output)
                            if (matchesAll && !cluster.All((ep) => ep.Utterance.Contains(outputsByEpisode[0][prev][propName], StringComparison.OrdinalIgnoreCase)))
                            {
                                matchedUpstreamPlaceholder = $"{{STEP_{prev}_$.{propName}}}";
                                break;
                            }
                        }
                    }
                }

                if (matchedUpstreamPlaceholder is not null)
                {
                    var isRaw = parsedByEpisode[0][s][key].IsRawLiteral;
                    stepParts.Add(isRaw
                        ? $"\"{EscapeCSharp(key)}\":{matchedUpstreamPlaceholder}"
                        : $"\"{EscapeCSharp(key)}\":\"{matchedUpstreamPlaceholder}\"");
                    var sampleUpstream = parsedByEpisode[0][s][key].RawText;
                    if (!string.IsNullOrWhiteSpace(sampleUpstream) && replyTemplate.Contains(sampleUpstream, StringComparison.OrdinalIgnoreCase))
                    {
                        replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(sampleUpstream), matchedUpstreamPlaceholder, RegexOptions.IgnoreCase);
                    }

                    continue;
                }

                // 2. Constant parameter across all episodes
                if (distinctVals.Length == 1 && !cluster.All(c => c.Utterance.Contains(distinctVals[0].RawText, StringComparison.OrdinalIgnoreCase)))
                {
                    stepParts.Add($"\"{EscapeCSharp(key)}\":{distinctVals[0].JsonLiteral}");
                    continue;
                }

                // 3. Parametric utterance slot (reuse existing slot index if the exact same per-episode values were already bound in an earlier step!)
                var perEpisodeVals = Enumerable.Range(0, cluster.Count).Select(e => parsedByEpisode[e][s][key].RawText).ToArray();
                if (!cluster.Select((ep, idx) => (ep, val: perEpisodeVals[idx]))
                    .All(pair => !string.IsNullOrWhiteSpace(pair.val) && pair.ep.Utterance.Contains(pair.val, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                foreach (var v in perEpisodeVals) { allSlotWords.Add(v); }

                var existingSlot = -1;
                for (var prevSlot = 0; prevSlot < slotIdx; prevSlot++)
                {
                    var prevCands = bindings[$"__slot_{prevSlot}_ep_vals"].Split('\u001F');
                    if (prevCands.Length == perEpisodeVals.Length
                        && prevCands.Zip(perEpisodeVals).All(static p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)))
                    {
                        existingSlot = prevSlot;
                        break;
                    }
                }

                int activeSlot;
                if (existingSlot >= 0)
                {
                    activeSlot = existingSlot;
                }
                else
                {
                    activeSlot = slotIdx++;
                    bindings[$"__slot_{activeSlot}_regex"] = InduceSlotRegex(cluster, perEpisodeVals);
                    bindings[$"__slot_{activeSlot}_candidates"] = string.Join('|', distinctVals.Select(static v => v.RawText));
                    bindings[$"__slot_{activeSlot}_ep_vals"] = string.Join('\u001F', perEpisodeVals);
                }

                var isNumericOrBool = parsedByEpisode[0][s][key].IsRawLiteral;
                stepParts.Add(isNumericOrBool
                    ? $"\"{EscapeCSharp(key)}\":{{SLOT_{activeSlot}}}"
                    : $"\"{EscapeCSharp(key)}\":\"{{SLOT_{activeSlot}}}\"");

                var firstVal = perEpisodeVals[0];
                if (!string.IsNullOrWhiteSpace(firstVal) && replyTemplate.Contains(firstVal, StringComparison.OrdinalIgnoreCase))
                {
                    replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(firstVal), $"{{SLOT_{activeSlot}}}", RegexOptions.IgnoreCase);
                }
            }

            bindings[$"__step_{s}_tool"] = toolName;
            bindings[$"__step_{s}_args"] = "{" + string.Join(',', stepParts) + "}";
        }

        // Also bind any upstream step output fields referenced in the final grounded reply!
        for (var prev = stepCount - 1; prev >= 0; prev--)
        {
            foreach (var (propName, sampleVal) in outputsByEpisode[0][prev])
            {
                if (sampleVal.Length >= 3
                    && !allSlotWords.Contains(sampleVal)
                    && replyTemplate.Contains(sampleVal, StringComparison.OrdinalIgnoreCase)
                    && cluster.All(ep => ep.ReplyText.Length > 0))
                {
                    replyTemplate = Regex.Replace(replyTemplate, Regex.Escape(sampleVal), $"{{STEP_{prev}_$.{propName}}}", RegexOptions.IgnoreCase);
                }
            }
        }

        var slotSubTokens = allSlotWords.SelectMany(ExtractKeywords).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cleanAnchors = anchorWords.Where(a => !allSlotWords.Contains(a) && !slotSubTokens.Contains(a)).ToArray();
        if (cleanAnchors.Length > 0)
        {
            bindings["anchors"] = string.Join('|', cleanAnchors);
        }

        bindings["__synthesized_step_count"] = stepCount.ToString(CultureInfo.InvariantCulture);
        bindings["__synthesized_reply_template"] = replyTemplate;
        bindings["__slot_count"] = slotIdx.ToString(CultureInfo.InvariantCulture);

        const string csharpChain = """
            if (!ctx["anchors"].Split('|').Any(a => utterance.Contains(a, StringComparison.OrdinalIgnoreCase))) return Abstain("no_anchor");
            var sc = int.Parse(ctx["__slot_count"], CultureInfo.InvariantCulture);
            var slots = new string[sc];
            for (var i = 0; i < sc; i++) {
                var m = Regex.Match(utterance, ctx[$"__slot_{i}_regex"], RegexOptions.IgnoreCase);
                var v = m.Success ? m.Groups["val"].Value : ctx[$"__slot_{i}_candidates"].Split('|').FirstOrDefault(c => utterance.Contains(c, StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrWhiteSpace(v)) return Abstain($"missing_slot_{i}");
                slots[i] = v;
            }
            var n = int.Parse(ctx["__synthesized_step_count"], CultureInfo.InvariantCulture);
            var calls = Enumerable.Range(0, n).Select(s => (ctx[$"__step_{s}_tool"], Enumerable.Range(0, sc).Aggregate(ctx[$"__step_{s}_args"], (a, i) => a.Replace($"{{SLOT_{i}}}", JsonEscape(slots[i]))))).ToArray();
            var rep = Enumerable.Range(0, sc).Aggregate(ctx["__synthesized_reply_template"], (r, i) => r.Replace($"{{SLOT_{i}}}", slots[i]));
            return CallMany(calls, rep);
            """;

        return new RuleExpression(
            $"rule:chain:{stepCount}steps:{clusterSig}",
            csharpChain,
            Seed: cluster.Count,
            ContextBindings: bindings,
            Score: 0.96f,
            HierarchyLevel: 2,
            AllowedCapabilities: [.. allowedTools.Distinct(StringComparer.Ordinal)]);
    }

    public static Dictionary<string, string> ExtractFlatJsonResultFields(string? resultJson)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            FlattenJsonElement(doc.RootElement, prefix: string.Empty, map, depth: 0);
        }
        catch (JsonException)
        {
        }

        return map;
    }

    public static string ResolveStepDataflowPlaceholders(
        string template,
        IReadOnlyList<Dictionary<string, string>> completedStepOutputs,
        bool escapeForJson)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("{STEP_", StringComparison.Ordinal))
        {
            return template;
        }

        var resolved = template;
        for (var prev = 0; prev < completedStepOutputs.Count; prev++)
        {
            foreach (var (propName, val) in completedStepOutputs[prev])
            {
                var token = $"{{STEP_{prev}_$.{propName}}}";
                if (resolved.Contains(token, StringComparison.Ordinal))
                {
                    var repl = escapeForJson
                        ? val.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
                        : val;
                    resolved = resolved.Replace(token, repl, StringComparison.Ordinal);
                }
            }
        }

        return resolved;
    }

    private static void FlattenJsonElement(JsonElement el, string prefix, Dictionary<string, string> target, int depth)
    {
        if (depth > 3)
        {
            return;
        }

        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                var key = prefix.Length == 0 ? prop.Name : $"{prefix}.{prop.Name}";
                FlattenJsonElement(prop.Value, key, target, depth + 1);
            }
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            if (prefix.Length > 0 && el.GetString() is { Length: > 0 } s)
            {
                target[prefix] = s;
            }
        }
        else if (el.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
        {
            if (prefix.Length > 0)
            {
                target[prefix] = el.GetRawText();
            }
        }
    }

    private static string InduceSlotRegex(IReadOnlyList<CognitiveEpisodeTrace> cluster, string[] slotValues)
    {
        // Discover common preceding prepositions/keywords right before the slot across episodes (e.g., "to <env>", "deploy <svc>", "for <user>")
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < cluster.Count; i++)
        {
            var utt = cluster[i].Utterance;
            var val = slotValues[i];
            var pos = utt.IndexOf(val, StringComparison.OrdinalIgnoreCase);
            if (pos > 0)
            {
                var before = utt[..pos].TrimEnd();
                var prevWord = before.Split([' ', '\t', '"', '\''], StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrWhiteSpace(prevWord) && prevWord.All(char.IsLetter))
                {
                    prefixes.Add(Regex.Escape(prevWord));
                }
            }

            var afterPos = pos + val.Length;
            if (pos >= 0 && afterPos < utt.Length)
            {
                var after = utt[afterPos..].TrimStart();
                var nextWord = after.Split([' ', '\t', '.', ',', '!', '?'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(nextWord) && nextWord.All(char.IsLetter))
                {
                    suffixes.Add(Regex.Escape(nextWord));
                }
            }
        }

        const string tokenPat = @"(?<val>[A-Za-z0-9_./:@-]+)";
        if (prefixes.Count > 0)
        {
            return $@"\b(?:{string.Join('|', prefixes)})\s+{tokenPat}";
        }

        if (suffixes.Count > 0)
        {
            return $@"{tokenPat}\s+(?:{string.Join('|', suffixes)})\b";
        }

        return @"$a"; // No structural cue -> fall back to candidate dictionary match
    }

    private static string BuildGroundedReplyTemplate(string sampleReply, Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)> args)
    {
        if (!string.IsNullOrWhiteSpace(sampleReply))
        {
            return sampleReply;
        }

        var summary = string.Join(", ", args.Select(static kv => $"{kv.Key}={kv.Value.RawText}"));
        return $"Executed ({summary}).";
    }

    private static Dictionary<string, (string RawText, string JsonLiteral, bool IsRawLiteral)>? ParseFlatJsonArgs(string argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var map = new Dictionary<string, (string, string, bool)>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                switch (prop.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        var s = prop.Value.GetString() ?? string.Empty;
                        map[prop.Name] = (s, prop.Value.GetRawText(), false);
                        break;
                    case JsonValueKind.Number:
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        var raw = prop.Value.GetRawText();
                        map[prop.Name] = (raw, raw, true);
                        break;
                    default:
                        return null;
                }
            }

            return map;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool JsonStructurallyEqual(string jsonA, string jsonB)
    {
        try
        {
            using var docA = JsonDocument.Parse(string.IsNullOrWhiteSpace(jsonA) ? "{}" : jsonA);
            using var docB = JsonDocument.Parse(string.IsNullOrWhiteSpace(jsonB) ? "{}" : jsonB);
            if (docA.RootElement.ValueKind != docB.RootElement.ValueKind)
            {
                return false;
            }

            if (docA.RootElement.ValueKind != JsonValueKind.Object)
            {
                return string.Equals(docA.RootElement.GetRawText(), docB.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
            }

            var propsA = docA.RootElement.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal).ToArray();
            var propsB = docB.RootElement.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal).ToArray();
            if (propsA.Length != propsB.Length)
            {
                return false;
            }

            for (var i = 0; i < propsA.Length; i++)
            {
                if (!string.Equals(propsA[i].Name, propsB[i].Name, StringComparison.Ordinal))
                {
                    return false;
                }

                var va = propsA[i].Value.ValueKind == JsonValueKind.String ? propsA[i].Value.GetString() : propsA[i].Value.GetRawText();
                var vb = propsB[i].Value.ValueKind == JsonValueKind.String ? propsB[i].Value.GetString() : propsB[i].Value.GetRawText();
                if (!string.Equals(va, vb, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return string.Equals(jsonA?.Trim(), jsonB?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string[] ExtractClusterIntentAnchors(
        IReadOnlyList<CognitiveEpisodeTrace> cluster,
        IReadOnlyList<CognitiveEpisodeTrace> foils)
    {
        var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var ep in cluster)
        {
            foreach (var kw in ExtractKeywords(ep.Utterance))
            {
                freq[kw] = freq.GetValueOrDefault(kw) + 1;
            }
        }

        var ranked = freq
            .OrderByDescending(static kv => kv.Value)
            .ThenByDescending(static kv => kv.Key.Length)
            .Select(static kv => kv.Key)
            .ToArray();

        // Prefer contrastive domain anchors that do NOT substring-match any out-of-cluster foil utterance (matching the rule's own Contains check!)
        var discriminative = ranked
            .Where(w => !foils.Any(f => f.Utterance.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(12)
            .ToArray();
        return discriminative.Length > 0 ? discriminative : [.. ranked.Take(12)];
    }

    private static string BuildToolSchemaSignature(CognitiveEpisodeTrace ep)
    {
        var sb = new StringBuilder();
        foreach (var tc in ep.ToolCalls)
        {
            sb.Append(tc.ToolName).Append('(');
            var parsed = ParseFlatJsonArgs(tc.ArgumentsJson);
            if (parsed is not null)
            {
                sb.Append(string.Join(',', parsed.Keys.OrderBy(static k => k, StringComparer.Ordinal)));
            }

            sb.Append(");");
        }

        return sb.ToString();
    }

    private static string ComputeClusterSignature(IReadOnlyList<CognitiveEpisodeTrace> cluster)
    {
        var key = cluster[0].ToolCalls.Count > 0
            ? BuildToolSchemaSignature(cluster[0])
            : cluster[0].ReplyText;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexStringLower(hash[..6]);
    }

    private async ValueTask<ConsciousnessDagCommit?> CommitConsciousnessMerkleSnapshotAsync(
        BrainId brain,
        BrainCognitiveContext ctx,
        int newlyPromotedRules,
        CancellationToken ct)
    {
        byte[] csrBytes;
        string? parentCid;
        int nodeCount, edgeCount;
        long tick;
        lock (ctx.Arena)
        {
            parentCid = ctx.Arena.LastMerkleCommitCid;
            csrBytes = ctx.Arena.ExportCsrBinary(parentCid);
            nodeCount = ctx.Arena.NodeCount;
            edgeCount = ctx.Arena.TotalEdgeCount;
            tick = ctx.Arena.CurrentTick;
        }

        var shardRanges = ChunkContentDefined(csrBytes);
        var shardCids = new string[shardRanges.Count];

        for (var i = 0; i < shardRanges.Count; i++)
        {
            var slice = csrBytes.AsMemory(shardRanges[i].Offset, shardRanges[i].Length);
            var cid = Convert.ToHexStringLower(SHA256.HashData(slice.Span));
            shardCids[i] = cid;
            if (_casStore is not null && !await _casStore.HasShardAsync(cid, ct).ConfigureAwait(false))
            {
                await _casStore.PutShardAsync(cid, slice, ct).ConfigureAwait(false);
            }
        }

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var commitMaterial = $"{NormalizeBrainId(brain)}|{parentCid ?? "root"}|{tick}|{string.Join(',', shardCids)}";
        var commitCid = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(commitMaterial)));

        var commit = new ConsciousnessDagCommit(
            CommitCid: commitCid,
            ParentCommitCid: parentCid,
            Tick: tick,
            TimestampUnixMs: nowMs,
            NodeCount: nodeCount,
            EdgeCount: edgeCount,
            PromotedRulesCount: newlyPromotedRules,
            ShardCids: shardCids);

        ctx.CommitsByCid[commitCid] = commit;
        lock (ctx.Arena)
        {
            ctx.Arena.LastMerkleCommitCid = commitCid;
        }

        if (_vectorStore is not null)
        {
            var commitJson = JsonSerializer.Serialize(commit, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit);
            await _vectorStore.UpsertBatchAsync(
                brain,
                "gi_commits",
                [
                    new VectorCompassEntry(
                        $"commit:{commitCid}",
                        "dag_commit",
                        commitCid[..12],
                        commitMaterial,
                        HybridMemoryEmbedder.LocalDeterministicEmbed(commitCid),
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["commitJson"] = commitJson,
                        }),
                ],
                ct).ConfigureAwait(false);
        }

        return commit;
    }

    private static List<(int Offset, int Length)> ChunkContentDefined(ReadOnlySpan<byte> data)
    {
        if (data.Length <= FastCdcChunkMin)
        {
            return [(0, data.Length)];
        }

        var chunks = new List<(int, int)>();
        var offset = 0;
        while (offset < data.Length)
        {
            var rem = data.Length - offset;
            if (rem <= FastCdcChunkMin)
            {
                chunks.Add((offset, rem));
                break;
            }

            var pos = offset + FastCdcChunkMin;
            var limit = offset + Math.Min(FastCdcChunkMax, rem);
            uint rolling = 0;
            while (pos < limit)
            {
                rolling = ((rolling << 5) + rolling) ^ data[pos];
                pos++;
                if ((rolling & 0x1FFFU) == 0)
                {
                    break;
                }
            }

            chunks.Add((offset, pos - offset));
            offset = pos;
        }

        return chunks;
    }

    private static List<(string NodeId, float Activation)> ExtractSalientConceptSeeds(BrainCognitiveContext ctx, string utterance)
    {
        var seeds = new List<(string, float)>();
        lock (ctx.Arena)
        {
            var overrideTriggerSet = ctx.OverrideTriggers
                .SelectMany(static ov => ov.TriggerConcepts)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var kw in ExtractKeywords(utterance))
            {
                var cid = $"concept:{kw}";
                if (ctx.Arena.TryGetNodeSlot(cid, out _))
                {
                    var act = overrideTriggerSet.Contains(cid) ? 1.0f : 0.88f;
                    seeds.Add((cid, act));
                }
            }
        }

        return seeds;
    }

    private static List<string> ExtractConceptNodeIds(
        string utterance,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls)
    {
        var list = new List<string>();
        foreach (var kw in ExtractKeywords(utterance).Take(10))
        {
            list.Add($"concept:{kw}");
        }

        foreach (var tc in toolCalls)
        {
            list.Add($"tool:{tc.ToolName}");
        }

        return [.. list.Distinct(StringComparer.Ordinal)];
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "into", "please", "right", "now",
        "can", "you", "could", "would", "should", "what", "when", "where", "which", "does",
        "our", "your", "their", "have", "has", "had", "will", "just", "all", "any", "are", "was",
    };

    private static string[] ExtractKeywords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                FlushToken(sb, list);
            }
        }

        if (sb.Length > 0)
        {
            FlushToken(sb, list);
        }

        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];

        static void FlushToken(StringBuilder b, List<string> acc)
        {
            var tok = b.ToString().Trim('-', '_');
            b.Clear();
            if (tok.Length >= 3 && !StopWords.Contains(tok))
            {
                // Normalize simple English plurals ("fridays" -> "friday") so overrides match singular/plural seamlessly
                if (tok.Length > 5 && tok.EndsWith("days", StringComparison.Ordinal))
                {
                    acc.Add(tok[..^1]);
                }

                acc.Add(tok);
            }
        }
    }

    internal static bool IsExplicitUserOverride(string utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return false;
        }

        var lower = utterance.ToLowerInvariant();
        return lower.Contains("override previous", StringComparison.Ordinal)
            || lower.Contains("override rule", StringComparison.Ordinal)
            || (lower.Contains("never ", StringComparison.Ordinal) && lower.Contains("override", StringComparison.Ordinal))
            || lower.StartsWith("override:", StringComparison.Ordinal)
            || lower.Contains("forget previous rule", StringComparison.Ordinal)
            || lower.Contains("отмени старое правило", StringComparison.Ordinal);
    }

    private static bool IsGenericOverrideVerb(string token)
        => token is "override" or "previous" or "rule" or "never" or "forget" or "stop" or "cancel"
            or "deploy" or "push" or "release" or "ship" or "run" or "execute";

    private static string EscapeCSharp(string s)
        => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string? TrimJsonQuotes(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return raw;
        }

        return raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"'
            ? raw[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
            : raw;
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;

    private BrainCognitiveContext ContextFor(BrainId brain)
        => _contexts.GetOrAdd(NormalizeBrainId(brain), static _ => new BrainCognitiveContext());

    private void TryPublishVizDelta(BrainId brain, BrainCognitiveContext ctx, ResonanceWaveResult wave, bool force = false)
    {
        var id = NormalizeBrainId(brain);
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var prev = _lastVizUnixMs.GetOrAdd(id, 0L);
        if (!force && nowMs - prev < (long)VizMinInterval.TotalMilliseconds && prev != 0L)
        {
            return;
        }

        _lastVizUnixMs[id] = nowMs;
        IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> edges;
        int ruleCount;
        lock (ctx.Arena)
        {
            edges = ctx.Arena.SnapshotEdges(maxEdges: 256);
            ruleCount = ctx.Arena.Rules.Count;
        }

        var s1 = Interlocked.Read(ref ctx.System1FastPathHits);
        var s2 = Interlocked.Read(ref ctx.System2Escalations);
        var offloadRatio = (s1 + s2) == 0 ? 0.0 : (double)s1 / (s1 + s2);

        var delta = new ResonanceVizDelta(
            id,
            wave.Tick,
            wave.ActiveRatio,
            wave.FractalDimension,
            [.. wave.ActiveNodes.Select(n =>
            {
                var lvl = 0;
                lock (ctx.Arena)
                {
                    if (ctx.Arena.TryGetNodeSlot(n.NodeId, out var slot))
                    {
                        lvl = slot.HierarchyLevel;
                    }
                }

                return (n.NodeId, n.Activation, lvl);
            })],
            edges,
            wave.Patterns,
            nowMs,
            System1OffloadRatio: offloadRatio,
            PromotedRuleCount: ruleCount);
        _latestDeltas[id] = delta;
        OnVizDeltaPublished?.Invoke(delta);
    }

    private sealed class BrainCognitiveContext
    {
        private const int MaxEpisodeWindow = 512;
        private readonly List<CognitiveEpisodeTrace> _episodes = [];

        public ResonanceArena Arena { get; } = new();
        public SemaphoreSlim HydrationGate { get; } = new(1, 1);
        public int Hydrated;
        public long System1FastPathHits;
        public long System2Escalations;
        public long RejectedPoisonedRules;
        public double LastFastPathLatencyMs;
        public int TotalEpisodesRecorded;
        public ConcurrentDictionary<string, string> PromotedClusterSignatures { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, ConsciousnessDagCommit> CommitsByCid { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, EngineeringPlaybook> PlaybooksById { get; } = new(StringComparer.Ordinal);
        public List<(string[] TriggerConcepts, string[] InhibitedRules, string RawText)> OverrideTriggers { get; } = [];

        public void RecordEpisode(CognitiveEpisodeTrace trace)
        {
            lock (_episodes)
            {
                TotalEpisodesRecorded++;
                if (_episodes.Count >= MaxEpisodeWindow)
                {
                    _episodes.RemoveAt(0);
                }

                _episodes.Add(trace);
            }
        }

        public CognitiveEpisodeTrace[] SnapshotEpisodes()
        {
            lock (_episodes)
            {
                return [.. _episodes];
            }
        }
    }
}

public sealed record SleepConsolidationReport(
    int PrunedSynapses,
    int PromotedAbstractions,
    int PromotedExecutableRules,
    int RejectedCandidateRules,
    string? CommitCid);

public sealed record PortableRuleDescriptor(
    RuleExpression Rule,
    string[] ConceptAnchors);

public sealed record PromotedSkillMeshBundle(
    string SourceBrainId,
    long ExportedAtUnixMs,
    PortableRuleDescriptor[] Rules);
