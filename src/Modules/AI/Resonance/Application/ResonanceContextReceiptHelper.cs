using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static partial class ResonanceContextReceiptHelper
{
    private static readonly Regex ZettelBracketRegex = ZettelBracketPattern();

    public static string ExtractUserQuery(IEnumerable<ChatMessage>? messages)
    {
        if (messages is null) { return string.Empty; }
        ChatMessage? lastUser = null;
        foreach (var msg in messages) { if (msg.Role == ChatRole.User) { lastUser = msg; } }
        return lastUser?.Text?.Trim() ?? string.Empty;
    }

    public static string[] ExtractWokenZettelIds(string? instructionsBlock)
    {
        if (string.IsNullOrWhiteSpace(instructionsBlock)) { return []; }
        var list = new List<string>();
        foreach (Match match in ZettelBracketRegex.Matches(instructionsBlock))
        {
            var id = match.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(id) && !list.Contains(id, StringComparer.Ordinal)) { list.Add(id); }
        }

        return [.. list];
    }

    public static List<(string ToolName, string ArgumentsJson, string ResultJson)> ExtractToolTraces(IEnumerable<ChatMessage>? responseMessages)
    {
        var traces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>();
        if (responseMessages is null) { return traces; }

        var callsById = new Dictionary<string, FunctionCallContent>(StringComparer.Ordinal);
        foreach (var msg in responseMessages)
        {
            foreach (var content in msg.Contents)
            {
                if (content is FunctionCallContent call && !string.IsNullOrWhiteSpace(call.CallId))
                {
                    callsById[call.CallId] = call;
                }
                else if (content is FunctionResultContent result && !string.IsNullOrWhiteSpace(result.CallId) && callsById.TryGetValue(result.CallId, out var matchedCall))
                {
                    traces.Add((matchedCall.Name, ToolJson.Serialize(matchedCall.Arguments), ToolJson.Serialize(result.Result)));
                }
            }
        }

        return traces;
    }

    public static string ExtractReplyText(IEnumerable<ChatMessage>? responseMessages)
    {
        if (responseMessages is null) { return string.Empty; }
        var sb = new StringBuilder();
        foreach (var msg in responseMessages)
        {
            if (msg.Role == ChatRole.Assistant && !string.IsNullOrEmpty(msg.Text)) { sb.Append(msg.Text); }
        }

        return sb.ToString();
    }

    public static void PromotePreferredTools(
        string[] preferredTools, List<AIFunction>? routableTools, List<AITool>? activeTools, List<AITool>? additionalTools, bool requireApproval)
    {
        if (activeTools is null || routableTools is null || preferredTools.Length == 0) { return; }
        var existingNames = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in preferredTools.Take(6))
        {
            if (string.IsNullOrWhiteSpace(name) || existingNames.Contains(name)) { continue; }
            var match = routableTools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
            if (match is null) { continue; }
            existingNames.Add(match.Name);
            var readOnly = (match as ContractTool)?.Schema.ReadOnly ?? false;
            activeTools.Add(ToolApproval.WithApprovalIfNeeded(match, readOnly, requireApproval));
            if (additionalTools is not null && !additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, match.Name, StringComparison.Ordinal)))
            {
                additionalTools.Add(match);
            }
        }
    }

    public static int DeriveAutoCompileVersion(string? domain, string? activeVennHeadId, Decisions.CompiledDecisionHeadDto[] heads)
    {
        var max = 0;
        foreach (var h in heads)
        {
            var matchesDomain = (!string.IsNullOrWhiteSpace(domain) && string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(activeVennHeadId)
                    && (string.Equals(h.Domain, activeVennHeadId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(h.OwnerSkillId, activeVennHeadId, StringComparison.OrdinalIgnoreCase)
                        || h.HeadId.Contains(activeVennHeadId, StringComparison.OrdinalIgnoreCase)));
            if (!matchesDomain) { continue; }
            var idx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && int.TryParse(h.HeadId[(idx + ":compiled:v".Length)..], out var cv) && cv > max) { max = cv; }
        }

        return max > 0 ? max : DeriveMaxHeadVersion(heads);
    }

    private static int DeriveMaxHeadVersion(Decisions.CompiledDecisionHeadDto[] heads)
    {
        var max = 0;
        foreach (var h in heads)
        {
            var idx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && int.TryParse(h.HeadId[(idx + ":compiled:v".Length)..], out var v) && v > max) { max = v; }
        }

        return max;
    }

    public static string MapGateSource(string? source) => source switch
    {
        "venn-head" => "VennCompiled",
        "outcome-store" => "OutcomeStore",
        "jev-escalation" => "HeuristicFallback",
        _ => "Abstain",
    };

    public static List<(string FailureClass, string FailedTarget, string? ReplacementTarget)> DetectToolFailureRecoveries(
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> traces)
    {
        var results = new List<(string FailureClass, string FailedTarget, string? ReplacementTarget)>();
        var pendingFailures = new List<(string FailureClass, string FailedTarget)>();
        foreach (var (toolName, argsJson, resultJson) in traces)
        {
            var failureClass = ClassifyToolFailure(toolName, resultJson);
            var target = ExtractCommandExecutable(toolName, argsJson) ?? toolName;
            if (failureClass is not null)
            {
                pendingFailures.Add((failureClass, target));
                continue;
            }

            if (pendingFailures.Count > 0)
            {
                foreach (var (fc, ft) in pendingFailures)
                {
                    if (!string.Equals(ft, target, StringComparison.OrdinalIgnoreCase)) { results.Add((fc, ft, target)); }
                }

                pendingFailures.Clear();
            }
        }

        foreach (var (fc, ft) in pendingFailures) { results.Add((fc, ft, null)); }
        return results;
    }

    public static async Task RecordRemoteFailureRecoveriesAsync(
        IResonanceField field, List<(string FailureClass, string FailedTarget, string? ReplacementTarget)> recoveries, CancellationToken ct)
    {
        foreach (var (fc, ft, rep) in recoveries)
        {
            await field.Inhibit(new KnotInhibition($"error:{fc}", [$"tool:{ft}"], -0.85f, fc), ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(rep))
            {
                await field.Observe(new KnotObservation(
                    $"tool:{rep}", DigitalBrain.Graph.KnotModality.ToolBinding, null, "resonance/error-recovery",
                    [$"tool:{ft}", $"error:{fc}", "knot:substitution"], OutcomeScore: 0.94f, Summary: $"{ft} -> {rep}"), ct).ConfigureAwait(false);
            }
        }
    }

    private static string? ClassifyToolFailure(string toolName, string resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) { return null; }
        if (resultJson.Contains("confinement_denied", StringComparison.OrdinalIgnoreCase)
            || resultJson.Contains(DigitalBrain.Capabilities.Storage.Confinement.ConfinementDenied.FixedMessage, StringComparison.Ordinal))
        {
            return "ConfinementDenied";
        }

        if (resultJson.Contains("is not recognized", StringComparison.OrdinalIgnoreCase)
            || resultJson.Contains("command not found", StringComparison.OrdinalIgnoreCase)
            || resultJson.Contains("\"found\":false", StringComparison.OrdinalIgnoreCase))
        {
            return "missing_executable";
        }

        return toolName.StartsWith("os_shell", StringComparison.OrdinalIgnoreCase)
            && resultJson.Contains("\"exitCode\":", StringComparison.OrdinalIgnoreCase)
            && !resultJson.Contains("\"exitCode\":0", StringComparison.OrdinalIgnoreCase)
            ? "non_zero_exit"
            : null;
    }

    private static string? ExtractCommandExecutable(string toolName, string argsJson)
    {
        if (!toolName.StartsWith("os_shell", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(argsJson)) { return null; }
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argsJson);
            if (!doc.RootElement.TryGetProperty("command", out var cmdEl) || cmdEl.GetString() is not { } cmd) { return null; }
            var first = cmd.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(first)) { return null; }
            var fileName = Path.GetFileName(first.Trim('"', '\''));
            var ext = Path.GetExtension(fileName);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sh", StringComparison.OrdinalIgnoreCase)
                ? fileName[..^ext.Length]
                : fileName;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    [GeneratedRegex(@"-\s*\([0-9.]+\)\s*\[([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex ZettelBracketPattern();
}
