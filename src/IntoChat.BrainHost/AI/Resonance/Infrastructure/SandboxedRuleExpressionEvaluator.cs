using IntoChat.Graph;
using IntoChat.Hosting;
using IntoChat.Modules.AI.Resonance.Domain;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Modules.AI.Resonance;

public sealed class SandboxedRuleExpressionEvaluator : IRuleExpressionEvaluator
{
    public const int MaxAllowedLines = 30;

    private static readonly string[] ForbiddenTokens =
    [
        "System.IO", "System.Net", "System.Diagnostics.Process", "System.Reflection",
        "Activator", "Assembly.", "Type.GetType", "DllImport", "LibraryImport", "unsafe ", "Environment.Exit",
    ];

    public ValueTask<(bool Valid, string? CompiledSha256, string[] Errors)> ValidateAndCompileAsync(
        RuleExpression rule,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ct.ThrowIfCancellationRequested();

        if (GenerativeSkillPlanMatcher.HasDeclarativePlan(rule))
        {
            return ValueTask.FromResult((true, (string?)GenerativeSkillPlanMatcher.ComputeSourceSha256(rule.CSharpExpressionSource), Array.Empty<string>()));
        }

        var preErrors = PrecheckSource(rule.RuleId, rule.CSharpExpressionSource);
        if (preErrors.Length > 0)
        {
            return ValueTask.FromResult((false, (string?)null, preErrors));
        }

        return ValueTask.FromResult((true, (string?)GenerativeSkillPlanMatcher.ComputeSourceSha256(rule.CSharpExpressionSource), Array.Empty<string>()));
    }

    public ValueTask<EvaluateRuleWireResponse> EvaluateRuleInJailAsync(
        RuleExpression rule,
        string? utterance = null,
        IReadOnlyDictionary<string, float>? activeFrontier = null,
        IReadOnlyDictionary<string, string>? extraBindings = null,
        int timeoutMs = 25,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _ = timeoutMs;
        ct.ThrowIfCancellationRequested();

        var merged = new Dictionary<string, string>(rule.ContextBindings, StringComparer.Ordinal);
        if (extraBindings is not null)
        {
            foreach (var (k, v) in extraBindings)
            {
                merged[k] = v;
            }
        }

        if (GenerativeSkillPlanMatcher.HasDeclarativePlan(rule))
        {
            return ValueTask.FromResult(GenerativeSkillPlanMatcher.EvaluateDeclarative(rule, merged, utterance ?? string.Empty, activeFrontier));
        }

        var preErrors = PrecheckSource(rule.RuleId, rule.CSharpExpressionSource);
        if (preErrors.Length > 0)
        {
            return ValueTask.FromResult(FailResponse(preErrors));
        }

        var sha = GenerativeSkillPlanMatcher.ComputeSourceSha256(rule.CSharpExpressionSource);
        return ValueTask.FromResult(new EvaluateRuleWireResponse(true, Abstained: true, sha, null, null, [], 1, 0, []));
    }

    public async ValueTask<object?> EvaluateAsync(string ruleId, string csharpExpression, IReadOnlyDictionary<string, string> bindings, long seed, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(bindings);
        var rule = new RuleExpression(ruleId, csharpExpression, seed, bindings, Score: 1.0f, HierarchyLevel: 1);
        var outcome = await EvaluateRuleInJailAsync(rule, ct: ct);
        if (!outcome.Succeeded)
        {
            throw new InvalidOperationException($"RuleExpression '{ruleId}' failed safety/execution gate: {string.Join("; ", outcome.Errors)}");
        }

        return outcome.ResponseText ?? outcome.ResultValueJson ?? outcome.CompiledSha256;
    }

    private static EvaluateRuleWireResponse FailResponse(string[] errors)
        => new(false, Abstained: true, string.Empty, null, null, [], 0, 0, errors);

    private static string[] PrecheckSource(string ruleId, string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return ["RuleExpression source cannot be empty."];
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
}
