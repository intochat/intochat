using System.Diagnostics;
using System.Text;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class GiTurnGrounding
{
    public static async Task<GiPreflightService.SystemTwoGroundingResult> RunAsync(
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
        var docsTask = FetchOfficialDocsLineAsync(hasEngineeringIntent, sdks, activeVennHeadId, selectedRoute, docs, ct);
        var refsTask = wave is null ? Task.FromResult<string?>(null) : HydrateWokenRefPreviewsCoreAsync(brain, recallQuery, wave, vectorStore, ct);
        await Task.WhenAll(docsTask, refsTask).ConfigureAwait(false);
        var (docsLine, docEntities) = await docsTask.ConfigureAwait(false);
        return new GiPreflightService.SystemTwoGroundingResult(docsLine, await refsTask.ConfigureAwait(false), docEntities);
    }

    public static async Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        if (vectorStore is null || wave.ActiveKnots.Count == 0) { return null; }
        var wokenRefs = wave.ActiveKnots
            .Where(static k => k.Activation >= 0.50f && k.KnotId.StartsWith("ref:", StringComparison.Ordinal))
            .Take(4)
            .Select(static k => k.KnotId)
            .ToHashSet(StringComparer.Ordinal);
        if (wokenRefs.Count == 0) { return null; }

        try
        {
            var localVec = HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            var hits = await vectorStore.SearchTopKAsync(brain, "gi_ingest_files", localVec, recallQuery, filter: null, topK: 8, ct).ConfigureAwait(false);
            var matched = hits.Where(h => wokenRefs.Contains(h.EntryId) && !string.IsNullOrWhiteSpace(h.Text)).Take(3).ToArray();
            if (matched.Length == 0) { return null; }

            var sb = new StringBuilder().AppendLine("[Ref Previews]");
            foreach (var hit in matched)
            {
                var snippet = hit.Text.Length <= 360 ? hit.Text.Trim() : hit.Text[..360].Trim() + "…";
                sb.Append("--- ").Append(hit.Title).AppendLine(" ---").AppendLine(snippet);
            }

            return sb.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"HydrateWokenRefPreviewsCoreAsync skipped: {ex.Message}");
            return null;
        }
    }

    private static async Task<(string? OfficialDocsLine, string[] StoredDocEntities)> FetchOfficialDocsLineAsync(
        bool hasEngineeringIntent,
        string[] sdks,
        string? activeVennHeadId,
        string selectedRoute,
        IDocumentationEntity? docs,
        CancellationToken ct)
    {
        if (!hasEngineeringIntent || docs is null || (sdks.Length == 0 && string.IsNullOrWhiteSpace(activeVennHeadId))) { return (null, []); }
        var docQuery = sdks.Length > 0 ? string.Join(' ', sdks) : (!string.IsNullOrWhiteSpace(selectedRoute) && !string.Equals(selectedRoute, "none", StringComparison.Ordinal) ? selectedRoute : string.Empty);
        if (string.IsNullOrWhiteSpace(docQuery)) { return (null, []); }

        try
        {
            using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budgetCts.CancelAfter(TimeSpan.FromMilliseconds(350));
            var hits = await docs.SearchOfficialDocsAsync(docQuery, maxResults: 2, budgetCts.Token).ConfigureAwait(false);
            if (hits.Length == 0) { return (null, []); }
            var entities = new List<string>(hits.Length + 1) { "entity.docs.official" };
            foreach (var h in hits) { if (!string.IsNullOrWhiteSpace(h.Url)) { entities.Add(h.Url); } }
            return ($"[OfficialDocsPreflight: {string.Join("; ", hits.Select(static h => $"{h.Title} ({h.Url})"))}]", [.. entities]);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var cached = Decisions.DocumentationIndexLookup.SearchOfflineCache(docQuery, 2);
            if (cached.Length == 0) { return (null, []); }
            var entities = new List<string>(cached.Length + 1) { "entity.docs.official" };
            foreach (var h in cached) { if (!string.IsNullOrWhiteSpace(h.Url)) { entities.Add(h.Url); } }
            return ($"[OfficialDocsPreflight: {string.Join("; ", cached.Select(static h => $"{h.Title} ({h.Url})"))}]", [.. entities]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"IDocumentationEntity preflight skipped: {ex.Message}");
            return (null, []);
        }
    }
}
