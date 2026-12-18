using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Stateless domain service for GI preflight classification, Stage 0 zero-double-read CAS attachment
/// seeding, and Stage 2 parallel System-2 grounding (official docs + woken ref previews).
/// </summary>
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
        ".cs", ".dart", ".ts", ".js", ".py", ".md", ".csproj", "src/", "tests/"
    ];

    private static readonly string[] VibeOsActionTokens =
    [
        "build", "create", "make", "open", "vibe", "compose"
    ];

    private static readonly string[] VibeOsScreenTokens =
    [
        "calculator", "app", "screen", "widget", "dashboard", "timer", "tracker"
    ];

    public sealed record SystemTwoGroundingResult(
        string? OfficialDocsLine,
        string? RefPreviewsBlock,
        string[] StoredDocEntities);

    public static bool HasVibeOsScreenIntent(string? query)
    {
        if (string.IsNullOrWhiteSpace(query) || HasExplicitEngineeringSignal(query))
        {
            return false;
        }

        var hasAction = false;
        foreach (var token in VibeOsActionTokens)
        {
            if (query.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                hasAction = true;
                break;
            }
        }

        if (!hasAction)
        {
            return false;
        }

        foreach (var token in VibeOsScreenTokens)
        {
            if (query.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasEngineeringIntent(string? query)
    {
        if (string.IsNullOrWhiteSpace(query) || HasVibeOsScreenIntent(query))
        {
            return false;
        }

        return HasExplicitEngineeringSignal(query);
    }

    private static bool HasExplicitEngineeringSignal(string query)
    {
        if (query.Contains("```", StringComparison.Ordinal)
            || query.Contains('\\', StringComparison.Ordinal)
            || query.Contains("::", StringComparison.Ordinal)
            || query.Contains("=>", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var token in EngineeringIntentTokens)
        {
            if (query.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, int promotedRuleCount)
    {
        if (promotedRuleCount <= 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(localDecision.WinningRuleId))
        {
            return true;
        }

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
        if (string.IsNullOrWhiteSpace(resonantPlaybookInstructions))
        {
            return null;
        }

        foreach (var rawLine in resonantPlaybookInstructions.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith("Tools: ", StringComparison.Ordinal))
            {
                var parsed = rawLine["Tools: ".Length..]
                    .Split("->", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(static t => t.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return parsed.Length > 0 ? parsed : null;
            }
        }

        return null;
    }

    public static string? AppendBlock(string? baseBlock, string? extraBlock)
    {
        if (string.IsNullOrWhiteSpace(extraBlock))
        {
            return baseBlock;
        }

        return string.IsNullOrWhiteSpace(baseBlock) ? extraBlock : $"{baseBlock}\n{extraBlock}";
    }

    /// <summary>
    /// Stage 0: resolves CAS attachment seeds without re-reading attachment bytes from
    /// <see cref="FileAttachmentStore"/> whenever pre-hashed CAS refs or <see cref="AttachmentRef.Sha256"/>
    /// / <see cref="AttachmentRef.BlobSha256"/> are already present.
    /// </summary>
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

        if (preHashedCasRefs is { Count: > 0 })
        {
            foreach (var casRef in preHashedCasRefs)
            {
                if (!string.IsNullOrWhiteSpace(casRef) && seen.Add(casRef))
                {
                    seeds.Add((casRef, 0.95f));
                }
            }
        }

        if (currentSaid?.Attachments is not { Length: > 0 } attachments)
        {
            return seeds;
        }

        foreach (var att in attachments)
        {
            var preHashed = !string.IsNullOrWhiteSpace(att.Sha256)
                ? att.Sha256
                : (!string.IsNullOrWhiteSpace(att.BlobSha256) ? att.BlobSha256 : null);

            if (preHashed is not null && preHashed.Length >= 16)
            {
                var nodeId = $"cas:file:{preHashed[..16].ToLowerInvariant()}";
                if (seen.Add(nodeId))
                {
                    seeds.Add((nodeId, 0.95f));
                }
                continue;
            }

            if (attachmentStore is null)
            {
                continue;
            }

            var stored = await attachmentStore.TryReadAsync(brain, att.Id, ct);
            if (stored is null || stored.Bytes.Length == 0)
            {
                continue;
            }

            var shaHex = casStore is not null
                ? await casStore.PutContentAsync(brain, stored.Bytes, ct)
                : Convert.ToHexStringLower(SHA256.HashData(stored.Bytes));
            var fallbackNodeId = $"cas:file:{shaHex[..16]}";
            if (seen.Add(fallbackNodeId))
            {
                seeds.Add((fallbackNodeId, 0.95f));
            }
        }

        return seeds;
    }

    /// <summary>
    /// Stage 2 (System-1 miss only): runs bounded official-docs search and woken ref preview
    /// hydration in parallel.
    /// </summary>
    public static async Task<SystemTwoGroundingResult> RunSystemTwoGroundingAsync(
        BrainId brain,
        string recallQuery,
        bool hasEngineeringIntent,
        string[] sdks,
        string? activeVennHeadId,
        string selectedRoute,
        IDocumentationEntity? docs,
        ResonanceWaveResult? wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        var docsTask = SearchOfficialDocsIfNeededAsync(
            hasEngineeringIntent,
            sdks,
            activeVennHeadId,
            selectedRoute,
            docs,
            ct);

        var refsTask = wave is not null
            ? HydrateWokenRefPreviewsCoreAsync(brain, recallQuery, wave, vectorStore, ct)
            : Task.FromResult<string?>(null);

        await Task.WhenAll(docsTask, refsTask);

        var (docsLine, docEntities) = await docsTask;
        var refPreviews = await refsTask;
        return new SystemTwoGroundingResult(docsLine, refPreviews, docEntities);
    }

    private static async Task<(string? DocsLine, string[] StoredEntities)> SearchOfficialDocsIfNeededAsync(
        bool hasEngineeringIntent,
        string[] sdks,
        string? activeVennHeadId,
        string selectedRoute,
        IDocumentationEntity? docs,
        CancellationToken ct)
    {
        if (!hasEngineeringIntent || docs is null || (sdks.Length == 0 && string.IsNullOrWhiteSpace(activeVennHeadId)))
        {
            return (null, []);
        }

        var docQuery = sdks.Length > 0
            ? string.Join(' ', sdks)
            : (!string.IsNullOrWhiteSpace(selectedRoute) && !string.Equals(selectedRoute, "none", StringComparison.Ordinal)
                ? selectedRoute
                : string.Empty);

        if (string.IsNullOrWhiteSpace(docQuery))
        {
            return (null, []);
        }

        try
        {
            var hits = await docs.SearchOfficialDocsAsync(docQuery, maxResults: 2, ct);
            if (hits.Length == 0)
            {
                return (null, []);
            }

            var entities = new List<string>(hits.Length + 1) { "entity.docs.official" };
            foreach (var h in hits)
            {
                if (!string.IsNullOrWhiteSpace(h.Url))
                {
                    entities.Add(h.Url);
                }
            }

            var line = $"[OfficialDocsPreflight: {string.Join("; ", hits.Select(static h => $"{h.Title} ({h.Url})"))}]";
            return (line, [.. entities]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"IDocumentationEntity preflight skipped: {ex.Message}");
            return (null, []);
        }
    }

    public static async Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        if (vectorStore is null || wave.ActiveKnots.Count == 0)
        {
            return null;
        }

        var wokenRefs = wave.ActiveKnots
            .Where(static k => k.Activation >= 0.50f && k.KnotId.StartsWith("ref:", StringComparison.Ordinal))
            .Take(4)
            .Select(static k => k.KnotId)
            .ToHashSet(StringComparer.Ordinal);
        if (wokenRefs.Count == 0)
        {
            return null;
        }

        try
        {
            var localVec = HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            var hits = await vectorStore.SearchTopKAsync(brain, "gi_ingest_files", localVec, recallQuery, filter: null, topK: 8, ct);
            var matched = hits
                .Where(h => wokenRefs.Contains(h.EntryId) && !string.IsNullOrWhiteSpace(h.Text))
                .Take(3)
                .ToArray();
            if (matched.Length == 0)
            {
                return null;
            }

            var sb = new StringBuilder();
            sb.AppendLine("[Ref Previews]");
            foreach (var hit in matched)
            {
                var snippet = hit.Text.Length <= 360 ? hit.Text.Trim() : hit.Text[..360].Trim() + "…";
                sb.Append("--- ").Append(hit.Title).AppendLine(" ---");
                sb.AppendLine(snippet);
            }

            return sb.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}
