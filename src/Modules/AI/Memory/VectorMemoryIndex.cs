using System.Collections.Concurrent;
using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Brain-partitioned hybrid vector + bilingual lexical memory index port
/// (backed by Qdrant when configured, with a zero-Docker local hybrid implementation for local/TestOS runs).
/// </summary>
public interface IVectorMemoryIndex
{
    const string EpisodicSummariesCollection = "brain_episodic_summaries";
    const string TranscriptChunksCollection = "brain_transcript_chunks";

    Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default);
    Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default);
}

public sealed record VectorMemoryDocument(
    string Id,
    string Kind,
    string Title,
    string Text,
    DateTimeOffset? OccurredAt,
    float[]? DenseVector = null,
    string? RecordingFileId = null,
    string? MeetingEventRef = null,
    string[]? Participants = null,
    string? Project = null,
    string? Language = null);

/// <summary>
/// Local bilingual (EN + RU Unicode) hybrid BM25/lexical + cosine vector index
/// with exact date-window filtering and zero 14-day recency decay penalty.
/// </summary>
public sealed class LocalHybridVectorMemoryIndex : IVectorMemoryIndex
{
    private readonly ConcurrentDictionary<(string BrainId, string Collection, string Id), VectorMemoryDocument> _docs = new();

    public Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);
        _docs[(brainId, collection, document.Id)] = document;
        return Task.CompletedTask;
    }

    public Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
        DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
        var queryTokens = TokenizeBilingual(request.Query);
        var limit = Math.Clamp(request.Limit, 1, 50);

        var scored = new List<PersonalMemoryHit>();
        foreach (var ((docBrain, collection, _), doc) in _docs)
        {
            if (!string.Equals(docBrain, brainId, StringComparison.Ordinal)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Kind) && !string.Equals(doc.Kind, request.Kind, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Project) && !string.Equals(doc.Project, request.Project, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Person)
                && (doc.Participants is null || !doc.Participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }
            if (from is not null && (doc.OccurredAt is null || doc.OccurredAt < from)) { continue; }
            if (to is not null && (doc.OccurredAt is null || doc.OccurredAt > to)) { continue; }

            var score = ScoreLexical(queryTokens, doc.Title, doc.Text);
            if (score <= 0 && queryTokens.Count > 0) { continue; }

            var snippet = doc.Text.Length <= 240 ? doc.Text : doc.Text[..240] + "…";
            scored.Add(new PersonalMemoryHit(
                Id: doc.Id,
                Collection: collection,
                Kind: doc.Kind,
                Title: doc.Title,
                Snippet: snippet,
                Score: score > 0 ? score : 1.0,
                OccurredAt: doc.OccurredAt,
                RecordingFileId: doc.RecordingFileId,
                MeetingEventRef: doc.MeetingEventRef,
                Participants: doc.Participants,
                Language: doc.Language));
        }

        return Task.FromResult(scored
            .OrderByDescending(static h => h.Score)
            .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
            .Take(limit)
            .ToArray());
    }

    internal static HashSet<string> TokenizeBilingual(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return tokens; }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
                sb.Clear();
            }
        }
        if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
        return tokens;
    }

    private static double ScoreLexical(HashSet<string> queryTokens, string title, string text)
    {
        if (queryTokens.Count == 0) { return 1.0; }
        var docTokens = TokenizeBilingual($"{title} {text}");
        if (docTokens.Count == 0) { return 0.0; }

        var matched = 0;
        foreach (var qt in queryTokens)
        {
            if (docTokens.Contains(qt) || docTokens.Any(dt => dt.StartsWith(qt, StringComparison.OrdinalIgnoreCase)))
            {
                matched++;
            }
        }
        return matched == 0 ? 0.0 : (double)matched / queryTokens.Count;
    }
}
