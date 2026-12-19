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

    [GeneratedRegex(@"-\s*\([0-9.]+\)\s*\[([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex ZettelBracketPattern();
}
