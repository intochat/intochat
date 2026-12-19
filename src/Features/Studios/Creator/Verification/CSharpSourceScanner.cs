using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Apps.Creator;

internal static partial class CSharpSourceScanner
{
    internal sealed record StructuralScan(
        string? StateType,
        string[] Commands,
        string[] Rules,
        string[] Events,
        string[] Triggers,
        string[] Capabilities);

    [GeneratedRegex(@"(?:\brecord\s+(?:sealed\s+)?([A-Za-z_]\w*State\w*)|(?:Neuron|AggregateScreen|ConnectionNeuron)<\s*([^>,\s]+)\s*>)", RegexOptions.CultureInvariant)]
    private static partial Regex StateTypePattern();

    [GeneratedRegex(@"Brain\.On<\s*([^>,\s]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainOnPattern();

    [GeneratedRegex(@"(?:Brain\.)?Get<\s*([^>,\s]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex BrainGetPattern();

    [GeneratedRegex(@"Follow<\s*([^>,\s]+)\s*,\s*([^>,\s]+)\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex FollowPattern();

    [GeneratedRegex(@"\[(?:DigitalBrain\.Neurons\.)?On\]\s*(?:public|private|internal|protected)?\s*(?:static\s+)?(?:async\s+)?[A-Za-z_<>.,?\s]+\s+([A-Za-z_]\w*)\s*\(\s*([^,\)\s]+)", RegexOptions.CultureInvariant)]
    private static partial Regex OnMethodPattern();

    [GeneratedRegex(@"(?:Reaction|Decision)<[^>]+>\s+([A-Za-z_]\w*)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex TransitionMethodPattern();

    [GeneratedRegex(@"Decision\.Rule\(\s*""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"Policies\.Guard\(\s*""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex PolicyGuardPattern();

    [GeneratedRegex(@"\[Signal\(\s*""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex SignalAttrPattern();

    [GeneratedRegex(@"(?:Brain\.Publish|PublishAsync|Reaction<[^>]+>)[^\n;]*?\bnew\s+([A-Za-z_][\w.]*)", RegexOptions.CultureInvariant)]
    private static partial Regex PublishedSignalPattern();

    public static async Task<StructuralScan> ScanViaRoslynAsync(
        IRoslyn? roslyn, ICodeGraph? codeGraph, string repositoryPathOrId, string? relativeFilePath, string? fallbackSource, CancellationToken ct)
    {
        var fallback = Scan(fallbackSource ?? string.Empty);
        var outline = await TryReadOutlineAsync(codeGraph, repositoryPathOrId, relativeFilePath, ct).ConfigureAwait(false);
        var symbolHits = await TrySearchSymbolsAsync(roslyn, repositoryPathOrId, ct).ConfigureAwait(false);
        return outline is null && symbolHits is null ? fallback : MergeRoslynHits(fallback, outline, symbolHits);
    }

    private static StructuralScan MergeRoslynHits(StructuralScan fallback, CodeFileOutline? outline, SymbolSearchResult? symbolHits)
    {
        var commands = new List<string>(fallback.Commands);
        var stateType = fallback.StateType;
        if (outline is not null)
        {
            foreach (var member in outline.Members)
            {
                if (member.Kind is "Method" && (member.Signature.Contains("Decision<", StringComparison.Ordinal) || member.Signature.Contains("Reaction<", StringComparison.Ordinal)))
                {
                    commands.Add(member.Name);
                }
                else if (stateType is null && member.Kind is "Record" or "Class" && member.Name.EndsWith("State", StringComparison.Ordinal))
                {
                    stateType = member.Name;
                }
            }
        }
        if (symbolHits is not null)
        {
            stateType ??= symbolHits.Items.FirstOrDefault(static s => s.Name.EndsWith("State", StringComparison.Ordinal))?.Name;
        }
        return fallback with { StateType = stateType, Commands = [.. commands.Distinct(StringComparer.Ordinal)] };
    }

    private static async Task<CodeFileOutline?> TryReadOutlineAsync(
        ICodeGraph? codeGraph, string repo, string? relativePath, CancellationToken ct)
    {
        if (codeGraph is null || string.IsNullOrWhiteSpace(repo) || string.IsNullOrWhiteSpace(relativePath)) { return null; }
        try { return await codeGraph.FileOutline(repo, relativePath, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException) { return null; }
    }

    private static async Task<SymbolSearchResult?> TrySearchSymbolsAsync(IRoslyn? roslyn, string query, CancellationToken ct)
    {
        if (roslyn is null || string.IsNullOrWhiteSpace(query)) { return null; }
        try { return await roslyn.FindSymbols(new SymbolSearch(query, Limit: 25), ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException) { return null; }
    }

    public static StructuralScan Scan(string csText)
    {
        if (string.IsNullOrWhiteSpace(csText)) { return new StructuralScan(null, [], [], [], [], []); }
        var stateType = ExtractStateType(csText);
        var triggers = new List<string>();
        var commands = new List<string>();
        var capabilities = new List<string>();
        CollectHandlers(csText, triggers, commands, capabilities);
        var rules = CollectRules(csText);
        var events = CollectEvents(csText);
        return new StructuralScan(
            stateType,
            [.. commands.Distinct(StringComparer.Ordinal)],
            [.. rules.Distinct(StringComparer.Ordinal)],
            [.. events.Distinct(StringComparer.Ordinal)],
            [.. triggers.Distinct(StringComparer.Ordinal)],
            [.. capabilities.Distinct(StringComparer.Ordinal)]);
    }

    private static string? ExtractStateType(string csText)
    {
        var match = StateTypePattern().Match(csText);
        if (!match.Success) { return null; }
        var raw = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        return StripNamespace(raw);
    }

    private static void CollectHandlers(string csText, List<string> triggers, List<string> commands, List<string> capabilities)
    {
        foreach (Match m in BrainOnPattern().Matches(csText))
        {
            var sig = StripNamespace(m.Groups[1].Value);
            triggers.Add(sig);
            commands.Add($"On<{sig}>");
        }
        foreach (Match m in BrainGetPattern().Matches(csText)) { capabilities.Add(StripNamespace(m.Groups[1].Value)); }
        foreach (Match m in FollowPattern().Matches(csText))
        {
            capabilities.Add(StripNamespace(m.Groups[1].Value));
            triggers.Add(StripNamespace(m.Groups[2].Value));
        }
        foreach (Match m in OnMethodPattern().Matches(csText))
        {
            var paramType = StripNamespace(m.Groups[2].Value);
            triggers.Add(paramType);
            commands.Add($"{m.Groups[1].Value} ({paramType})");
        }
        foreach (Match m in TransitionMethodPattern().Matches(csText)) { commands.Add(m.Groups[1].Value); }
    }

    private static List<string> CollectRules(string csText)
    {
        var rules = new List<string>();
        foreach (Match m in RulePattern().Matches(csText)) { rules.Add(m.Groups[1].Value); }
        foreach (Match m in PolicyGuardPattern().Matches(csText))
        {
            rules.Add("policy_guard");
            if (m.Groups[1].Value is { Length: > 0 } name) { rules.Add($"policy:{name}"); }
        }
        return rules;
    }

    private static List<string> CollectEvents(string csText)
    {
        var events = new List<string>();
        foreach (Match m in SignalAttrPattern().Matches(csText)) { events.Add(m.Groups[1].Value); }
        foreach (Match m in PublishedSignalPattern().Matches(csText))
        {
            var name = StripNamespace(m.Groups[1].Value);
            if (!string.Equals(name, "CancellationToken", StringComparison.Ordinal)) { events.Add(name); }
        }
        return events;
    }

    private static string StripNamespace(string name)
    {
        var trimmed = name.Trim();
        var dot = trimmed.LastIndexOf('.');
        return dot >= 0 && dot + 1 < trimmed.Length ? trimmed[(dot + 1)..] : trimmed;
    }
}
