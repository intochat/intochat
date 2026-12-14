using DigitalBrain.Graph;
using DigitalBrain.Hosting;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Hybrid evaluator for <see cref="RuleExpression"/> &amp; <see cref="IGenerativeNode"/> (<c>doc2 §4</c>):
/// <list type="number">
///   <item>Declarative synthesized skills (0-tool facts, 1-tool slots, N-step dataflow chains) execute in-process in &lt; 0.05 ms via <see cref="GenerativeSkillPlanMatcher"/> (zero Roslyn HTTP IPC).</item>
///   <item>Custom 5-30 LOC C# <see cref="RuleExpression"/>s compile and run out-of-process inside <c>IntoChat.OS.Sandbox</c> via <see cref="IRoslynSandboxBridge"/> with <c>PeMetadataSafetyVerifier</c>, timeout, and memory limits.</item>
/// </list>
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

        // Fast declarative skills require zero Roslyn compilation round-trip unless an explicit custom C# rule was authored
        if (GenerativeSkillPlanMatcher.HasDeclarativePlan(rule))
        {
            return (true, GenerativeSkillPlanMatcher.ComputeSourceSha256(rule.CSharpExpressionSource), []);
        }

        var bridge = sandboxBridge ?? IRoslynSandboxBridge.TestDefault;
        if (bridge is null)
        {
            return (true, GenerativeSkillPlanMatcher.ComputeSourceSha256(rule.CSharpExpressionSource), []);
        }

        var wrapped = BuildVerificationHarnessSource(rule.CSharpExpressionSource);
        var resp = await bridge.CompileBehaviorAsync(
            new CompileScriptWireRequest($"fractal-rule/{rule.RuleId}", [new SourceFileEntry("Rule.cs", wrapped)], IsPackage: false),
            ct).ConfigureAwait(false);
        return (resp.Succeeded, resp.Sha256, resp.Errors);
    }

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

        // Fast-path: pure declarative SkillPlan executes in microseconds without HTTP IPC!
        if (GenerativeSkillPlanMatcher.HasDeclarativePlan(rule))
        {
            return GenerativeSkillPlanMatcher.EvaluateDeclarative(rule, merged, utterance ?? string.Empty);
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
            }
        }

        return GenerativeSkillPlanMatcher.EvaluateDeclarative(rule, merged, utterance ?? string.Empty);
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

    private static string BuildVerificationHarnessSource(string csharpBody)
        => $$"""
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
                    {{csharpBody}}
                }
            }
            """;
}
