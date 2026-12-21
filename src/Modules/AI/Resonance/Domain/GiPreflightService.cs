using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class GiPreflightService
{
    private static readonly string[] EngineeringIntentTokens =
    [
        "code", "class", "method", "function", "interface", "struct", "record", "enum", "namespace",
        "bug", "fix", "error", "exception", "stacktrace", "compile", "test", "unit test",
        "refactor", "architect", "ddd", "cqrs", "orleans", "grain", "neuron", "aspire", "dotnet",
        "csharp", "c#", "dart", "flutter", "typescript", "python", "rust", "sql", "sqlite",
        "git", "branch", "commit", "merge", "pr", "pull request", "diff", "repo", "repository",
        "file", "folder", "path", "csproj", "slnx", "json", "yaml", "docker", "api", "endpoint",
        "grpc", "http", "websocket", "mcp", "sdk", "package", "nuget", "aot", "simd", "latency",
        "benchmark", "profiler", "memory leak", "deadlock", "async", "await", "roslyn", "analyzer",
        ".cs", ".dart", ".ts", ".js", ".py", ".md", ".csproj", "src/", "tests/",
        ".exe", ".dll", "disassemble", "decompile", "binary", "inspect", "powershell", "cmd", "cli", "grep", "glob"
    ];

    private static readonly string[] VibeOsActionTokens = ["build", "create", "make", "open", "vibe", "compose"];
    private static readonly string[] VibeOsScreenTokens = ["calculator", "app", "screen", "widget", "dashboard", "timer", "tracker"];

    public sealed record SystemTwoGroundingResult(string? OfficialDocsLine, string? RefPreviewsBlock, string[] StoredDocEntities);

    public static bool HasVibeOsScreenIntent(string? query)
    {
        if (string.IsNullOrWhiteSpace(query) || HasExplicitEngineeringSignal(query))
        {
            return false;
        }

        return VibeOsActionTokens.Any(t => query.Contains(t, StringComparison.OrdinalIgnoreCase))
            && VibeOsScreenTokens.Any(t => query.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    public static bool HasEngineeringIntent(string? query)
        => !string.IsNullOrWhiteSpace(query) && !HasVibeOsScreenIntent(query) && HasExplicitEngineeringSignal(query);

    public static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, int promotedRuleCount)
    {
        if (promotedRuleCount <= 0) { return false; }
        if (!string.IsNullOrWhiteSpace(localDecision.WinningRuleId)) { return true; }

        var strongStructuralHits = localDecision.Wave.ActiveKnots.Count(static k =>
            k.Activation >= 0.55f
            && (k.KnotId.StartsWith("ref:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("zettel:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("skill:", StringComparison.Ordinal)));
        if (strongStructuralHits >= 2 && !string.IsNullOrWhiteSpace(localDecision.ResonantTopologyBlock))
        {
            return false;
        }

        return localDecision.Wave.ActiveKnots.Any(static k => k.Activation >= 0.35f);
    }

    public static string[]? ExtractResonantToolHints(string? resonantPlaybookInstructions)
    {
        if (string.IsNullOrWhiteSpace(resonantPlaybookInstructions)) { return null; }
        foreach (var rawLine in resonantPlaybookInstructions.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (!trimmed.StartsWith("Tools: ", StringComparison.Ordinal)) { continue; }
            var parsed = trimmed["Tools: ".Length..]
                .Split(" -> ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(static t => t.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return parsed.Length > 0 ? parsed : null;
        }

        return null;
    }

    public static string? AppendBlock(string? baseBlock, string? extraBlock)
    {
        if (string.IsNullOrWhiteSpace(extraBlock)) { return baseBlock; }
        return string.IsNullOrWhiteSpace(baseBlock) ? extraBlock : $"{baseBlock}\n{extraBlock}";
    }

    public static async Task<List<(string NodeId, float Activation)>> ResolveAttachmentCasSeedsAsync(
        BrainId brain,
        Said? currentSaid,
        IReadOnlyList<string>? preHashedCasRefs,
        FileAttachmentStore? attachmentStore,
        IBrainCasStore? casStore,
        CancellationToken ct)
    {
        var seeds = new List<(string NodeId, float Activation)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        AddPreHashedRefs(preHashedCasRefs, seeds, seen);

        if (currentSaid?.Attachments is not { Length: > 0 } attachments) { return seeds; }
        foreach (var att in attachments)
        {
            var nodeId = await ResolveSingleAttachmentSeedAsync(brain, att, attachmentStore, casStore, ct).ConfigureAwait(false);
            if (nodeId is not null && seen.Add(nodeId)) { seeds.Add((nodeId, 0.95f)); }
        }

        return seeds;
    }

    public static Task<SystemTwoGroundingResult> RunSystemTwoGroundingAsync(
        BrainId brain,
        string recallQuery,
        bool hasEngineeringIntent,
        string[] sdks,
        string? activeVennHeadId,
        string selectedRoute,
        Entities.IDocumentationEntity? docs,
        ResonanceWaveResult? wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
        => GiTurnGrounding.RunAsync(brain, recallQuery, hasEngineeringIntent, sdks, activeVennHeadId, selectedRoute, docs, wave, vectorStore, ct);

    public static Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
        => GiTurnGrounding.HydrateWokenRefPreviewsCoreAsync(brain, recallQuery, wave, vectorStore, ct);

    private static bool HasExplicitEngineeringSignal(string query)
    {
        if (query.Contains("```", StringComparison.Ordinal) || query.Contains('\\', StringComparison.Ordinal)
            || query.Contains("::", StringComparison.Ordinal) || query.Contains("=>", StringComparison.Ordinal))
        {
            return true;
        }

        return EngineeringIntentTokens.Any(tok => ContainsEngineeringToken(query, tok));
    }

    private static bool ContainsEngineeringToken(string query, string token)
    {
        if (token.Length > 3 || !token.All(char.IsAsciiLetter))
        {
            return query.Contains(token, StringComparison.OrdinalIgnoreCase);
        }

        var pos = 0;
        while (pos <= query.Length - token.Length)
        {
            var idx = query.IndexOf(token, pos, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) { return false; }
            var leftOk = idx == 0 || !char.IsLetterOrDigit(query[idx - 1]);
            var end = idx + token.Length;
            var rightOk = end == query.Length || !char.IsLetterOrDigit(query[end]);
            if (leftOk && rightOk) { return true; }
            pos = idx + 1;
        }
        return false;
    }

    private static void AddPreHashedRefs(IReadOnlyList<string>? preHashedCasRefs, List<(string NodeId, float Activation)> seeds, HashSet<string> seen)
    {
        if (preHashedCasRefs is not { Count: > 0 }) { return; }
        foreach (var casRef in preHashedCasRefs)
        {
            if (!string.IsNullOrWhiteSpace(casRef) && seen.Add(casRef)) { seeds.Add((casRef, 0.95f)); }
        }
    }

    private static async Task<string?> ResolveSingleAttachmentSeedAsync(
        BrainId brain,
        AttachmentRef att,
        FileAttachmentStore? attachmentStore,
        IBrainCasStore? casStore,
        CancellationToken ct)
    {
        var preHashed = !string.IsNullOrWhiteSpace(att.Sha256) ? att.Sha256 : (!string.IsNullOrWhiteSpace(att.BlobSha256) ? att.BlobSha256 : null);
        if (preHashed is not null && preHashed.Length >= 16)
        {
            return $"cas:file:{preHashed[..16].ToLowerInvariant()}";
        }

        if (attachmentStore is null) { return null; }
        var stored = await attachmentStore.TryReadAsync(brain, att.Id, ct).ConfigureAwait(false);
        if (stored is null || stored.Bytes.Length == 0) { return null; }
        var shaHex = casStore is not null
            ? await casStore.PutContentAsync(brain, stored.Bytes, ct).ConfigureAwait(false)
            : Convert.ToHexStringLower(SHA256.HashData(stored.Bytes));
        return $"cas:file:{shaHex[..16]}";
    }
}
