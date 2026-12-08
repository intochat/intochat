using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Unified personal memory neuron (<c>ai.personal-memory</c>) providing voice-optimized
/// bilingual hybrid search (via durable DI-registered <see cref="IVectorMemoryIndex"/>)
/// and structured Cypher 25 graph enrichment (via <see cref="IRelateGraph"/>).
/// </summary>
[Neuron("ai.personal-memory")]
internal sealed class PersonalMemoryNeuron(
    IVectorMemoryIndex index,
    Attachments.FileAttachmentStore? attachmentStore = null) : DigitalBrain.Neurons.Neuron, IPersonalMemory
{
    private readonly EpisodeMemoryPipeline _pipeline = new(index);

    public Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default)
        => index.SearchAsync(Id.Brain.Value, request, ct);

    public Task RecordTurnChunk(
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants = null,
        CancellationToken ct = default)
        => _pipeline.RecordInstantTurnChunkAsync(
            Id.Brain.Value,
            conversationId,
            kind,
            trust,
            title,
            chunk,
            participants,
            TryGetGraph(),
            ct);

    public async Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default)
    {
        var result = await _pipeline.RecordEpisodeAsync(Id.Brain.Value, episode, TryGetGraph(), ct).ConfigureAwait(true);
        if (result.LearnedOwnerPreferences.Length > 0 && Context.ClassOf(IWorkingMemory.NeuronType) is not null)
        {
            try
            {
                var wm = Brain.Get<IWorkingMemory>(IWorkingMemory.DefaultKey);
                var existing = await wm.GetSlice(WorkingMemorySliceKind.User).ConfigureAwait(true);
                var lines = (existing?.Content ?? string.Empty)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList();
                var changed = false;
                foreach (var pref in result.LearnedOwnerPreferences)
                {
                    if (!lines.Contains("- " + pref, StringComparer.OrdinalIgnoreCase))
                    {
                        lines.Add("- " + pref);
                        changed = true;
                    }
                }
                if (changed)
                {
                    var joined = string.Join('\n', lines);
                    if (joined.Length > WorkingMemoryNeuron.MaxUserCharacters)
                    {
                        joined = joined[^WorkingMemoryNeuron.MaxUserCharacters..];
                    }
                    await wm.SetSlice(WorkingMemorySliceKind.User, joined).ConfigureAwait(true);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation($"ai.personal-memory WorkingMemory preference sync skipped: {ex.Message}");
            }
        }
        return result;
    }

    public Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default)
        => _pipeline.BuildTurnContextAsync(Id.Brain.Value, query, Context.Time.GetUtcNow(), TryGetGraph(), limit, ct);

    private IRelateGraph? TryGetGraph()
    {
        try
        {
            if (Context.ClassOf(IRelateGraph.TypeName) is null && Context.ClassOf("relate") is null)
            {
                return null;
            }
            return Brain.Get<IRelateGraph>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.personal-memory RelateDB lookup skipped: {ex.Message}");
            return null;
        }
    }

    public async Task<SqliteAttachmentImportResult> ImportSqliteAttachments(string[] attachmentIds, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (attachmentStore is null || attachmentIds is not { Length: > 0 })
        {
            return new SqliteAttachmentImportResult(0, 0, 0, 0, 0, 0, 0, 0);
        }

        var sqlitePaths = new List<string>();
        foreach (var rawId in attachmentIds.Distinct(StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(rawId)) { continue; }
            var meta = await attachmentStore.TryReadMetadataAsync(Id.Brain, rawId.Trim(), ct).ConfigureAwait(true);
            if (meta is null || !Attachments.AttachmentValidator.IsSqliteMediaType(meta.MediaType))
            {
                continue;
            }

            var path = await attachmentStore.TryResolveBlobPathAsync(Id.Brain, meta.Id, ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(path))
            {
                sqlitePaths.Add(path);
            }
        }

        if (sqlitePaths.Count == 0)
        {
            return new SqliteAttachmentImportResult(0, 0, 0, 0, 0, 0, 0, 0);
        }

        IRelateGraph? graph = null;
        try { graph = Brain.Get<IRelateGraph>(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.personal-memory RelateDB lookup skipped during SQLite import: {ex.Message}");
        }

        Agents.Context.IAgentContext? standing = null;
        try
        {
            if (Context.ClassOf("agent-context") is not null)
            {
                standing = Brain.Get<Agents.Context.IAgentContext>(Conversations.ConversationSupport.NormalizeContextNeuronId(Id.Brain, "context/personal.standing"));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.personal-memory standing context lookup skipped: {ex.Message}");
        }

        var importer = new PersonalExportsImporter(index);
        var report = await importer.ImportDetectedSqliteFilesAsync(
            Id.Brain.Value,
            sqlitePaths,
            graph,
            standing,
            tasks: null,
            ct).ConfigureAwait(true);

        return new SqliteAttachmentImportResult(
            FilesImported: sqlitePaths.Count,
            MeetingsProcessed: report.MeetingsProcessed,
            RecordingsProcessed: report.RecordingsProcessed,
            MatchedRecordings: report.MatchedRecordings,
            SummaryVectorsUpserted: report.SummaryVectorsUpserted,
            TranscriptChunksUpserted: report.TranscriptChunksUpserted,
            ActionItemsExtracted: report.ActionItems.Length,
            GraphBatchesExecuted: report.GraphBatchesExecuted);
    }

    public async Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrEmail)) { return null; }
        var query = nameOrEmail.Trim().TrimStart('@');

        var hitsTask = index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: string.Empty,
            Person: query,
            Limit: 10), ct);

        string? graphName = null;
        string? graphEmail = null;
        string? graphOrg = null;
        string[] openCommitments = [];

        try
        {
            var graph = Brain.Get<IRelateGraph>();
            var cypher = """
                MATCH (p:Person)
                WHERE toLower(p.name) CONTAINS $q OR toLower(p.email) CONTAINS $q
                OPTIONAL MATCH (p)-[:AFFILIATED_WITH]->(o:Organization)
                OPTIONAL MATCH (a:ActionItem {status: 'open'})-[:ASSIGNED_TO]->(p)
                RETURN p.name AS name, p.email AS email, o.name AS org, collect(DISTINCT a.text) AS commitments
                LIMIT 5
                """;
            var res = await graph.QueryRead(cypher, new Dictionary<string, object?> { ["q"] = query.ToLowerInvariant() }, maxRows: 5, ct: ct);
            if (res.Succeeded && res.Rows.Count > 0)
            {
                var row = res.Rows[0];
                graphName = row.TryGetValue("name", out var n) ? n?.ToString() : null;
                graphEmail = row.TryGetValue("email", out var e) ? e?.ToString() : null;
                graphOrg = row.TryGetValue("org", out var o) ? o?.ToString() : null;
                if (row.TryGetValue("commitments", out var c))
                {
                    openCommitments = ExtractStringArray(c);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.personal-memory RelateDB PersonBrief skipped: {ex.Message}");
        }

        var hits = await hitsTask;
        if (hits.Length == 0 && graphName is null && graphEmail is null) { return null; }

        // Deduplicate Qdrant chunk hits by meeting/recording identity so one meeting does not repeat 5x.
        var uniqueMeetings = hits
            .GroupBy(static h => h.MeetingEventRef ?? h.RecordingFileId ?? h.Title, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .ToArray();

        return new PersonBriefResult(
            Name: graphName ?? nameOrEmail.Trim(),
            Email: graphEmail ?? (nameOrEmail.Contains('@') && nameOrEmail.Contains('.') ? nameOrEmail.Trim() : null),
            Organization: graphOrg,
            SharedMeetingCount: uniqueMeetings.Length,
            RecentMeetings: [.. uniqueMeetings.Take(5).Select(static h => h.Title)],
            OpenCommitments: openCommitments);
    }

    public async Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileId)) { return null; }
        var cleanId = fileId.Trim();

        var hitsTask = index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: cleanId,
            Limit: 5), ct);

        string? graphTitle = null;
        string? graphSummary = null;
        string[] decisions = [];
        string[] actionItems = [];

        try
        {
            var graph = Brain.Get<IRelateGraph>();
            var cypher = """
                MATCH (r:Recording {fileId: $fileId})
                OPTIONAL MATCH (r)-[:PRODUCED_DECISION]->(d:Decision)
                OPTIONAL MATCH (r)-[:PRODUCED_ACTION]->(a:ActionItem)
                RETURN r.title AS title, r.summary AS summary, collect(DISTINCT d.text) AS decisions, collect(DISTINCT a.text) AS actions
                LIMIT 1
                """;
            var res = await graph.QueryRead(cypher, new Dictionary<string, object?> { ["fileId"] = cleanId }, maxRows: 1, ct: ct);
            if (res.Succeeded && res.Rows.Count > 0)
            {
                var row = res.Rows[0];
                graphTitle = row.TryGetValue("title", out var t) ? t?.ToString() : null;
                graphSummary = row.TryGetValue("summary", out var s) ? s?.ToString() : null;
                if (row.TryGetValue("decisions", out var d))
                {
                    decisions = ExtractStringArray(d);
                }
                if (row.TryGetValue("actions", out var a))
                {
                    actionItems = ExtractStringArray(a);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.personal-memory RelateDB ReadRecording skipped: {ex.Message}");
        }

        var hits = await hitsTask;
        var match = hits.FirstOrDefault(h => string.Equals(h.RecordingFileId, cleanId, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault();
        if (match is null && graphTitle is null) { return null; }

        return new RecordingReadResult(
            FileId: cleanId,
            Title: graphTitle ?? match?.Title ?? cleanId,
            Summary: graphSummary ?? match?.Snippet ?? string.Empty,
            Decisions: decisions,
            ActionItems: actionItems);
    }

    private static string[] ExtractStringArray(object? value)
    {
        if (value is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Array } arr)
        {
            var list = new List<string>();
            foreach (var item in arr.EnumerateArray())
            {
                var s = item.ValueKind == System.Text.Json.JsonValueKind.String ? item.GetString() : item.ToString();
                if (!string.IsNullOrWhiteSpace(s)) { list.Add(s); }
            }
            return [.. list];
        }

        if (value is IEnumerable<object?> seq)
        {
            return [.. seq.Select(static x => x?.ToString()).Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s!)];
        }

        return [];
    }
}
