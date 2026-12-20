using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

public static partial class EpistemicClaimGraph
{
    public static string DeterministicClaimId(string scopeKey, string topic, string statement)
        => "claim:" + ComputeShortHash(scopeKey, topic, statement);

    public static string DeterministicQuestionId(string scopeKey, string topic, string prompt)
        => "question:" + ComputeShortHash(scopeKey, topic, prompt);

    public static EpistemicChangeRecord BuildMeetingChangeRecord(
        string scopeKey,
        string episodeId,
        string authorId,
        string topic,
        string[] decisions,
        string[] openQuestions,
        DateTimeOffset recordedAt,
        IReadOnlyDictionary<string, string>? supersedesByClaimId = null,
        IReadOnlyDictionary<string, string>? answersByQuestionId = null)
    {
        var recordedMs = recordedAt.ToUnixTimeMilliseconds();
        var normTopic = NormalizeText(topic);
        var claims = new List<EpistemicClaim>();
        var questions = new List<EpistemicQuestion>();
        var edges = new List<EpistemicEdge>();

        CollectClaims(scopeKey, episodeId, authorId, normTopic, decisions, recordedMs, supersedesByClaimId, answersByQuestionId, claims, edges);
        CollectQuestions(scopeKey, episodeId, authorId, normTopic, openQuestions, recordedMs, questions, edges);

        var contentHash = ComputeChangeHash(scopeKey, claims, questions, edges);
        return new EpistemicChangeRecord(
            ChangeId: "change:" + contentHash[..16],
            ScopeKey: scopeKey,
            AuthorId: authorId,
            RecordedAtUnixMs: recordedMs,
            Claims: [.. claims],
            Questions: [.. questions],
            Edges: [.. edges],
            ContentHash: contentHash);
    }

    public static async Task ApplyChangeAsync(IRelateGraph graph, EpistemicChangeRecord change, CancellationToken ct = default)
    {
        foreach (var claim in change.Claims)
        {
            await UpsertClaimNodeAsync(graph, claim, ct).ConfigureAwait(false);
        }

        foreach (var question in change.Questions)
        {
            await UpsertQuestionNodeAsync(graph, question, ct).ConfigureAwait(false);
        }

        foreach (var edge in change.Edges)
        {
            _ = await graph.UpsertRelationshipAsync(
                edge.FromLabel, "id", edge.FromId, ToRelType(edge.Relation), edge.ToLabel, "id", edge.ToId,
                new Dictionary<string, object?> { ["authorId"] = edge.AuthorId, ["recordedAtMs"] = edge.RecordedAtUnixMs }, ct).ConfigureAwait(false);
        }
    }

    private static async Task UpsertClaimNodeAsync(IRelateGraph graph, EpistemicClaim claim, CancellationToken ct)
    {
        await UpsertTopicAsync(graph, claim.Topic, ct).ConfigureAwait(false);
        _ = await graph.UpsertNodeAsync("Claim", "id", claim.ClaimId, new Dictionary<string, object?>
        {
            ["id"] = claim.ClaimId,
            ["scopeKey"] = claim.ScopeKey,
            ["topic"] = claim.Topic,
            ["statement"] = claim.Statement,
            ["authorId"] = claim.AuthorId,
            ["episodeId"] = claim.EpisodeId,
            ["recordedAtMs"] = claim.RecordedAtUnixMs,
            ["confidence"] = claim.Confidence,
            ["signature"] = claim.Signature,
        }, ct).ConfigureAwait(false);
    }

    private static async Task UpsertQuestionNodeAsync(IRelateGraph graph, EpistemicQuestion question, CancellationToken ct)
    {
        await UpsertTopicAsync(graph, question.Topic, ct).ConfigureAwait(false);
        _ = await graph.UpsertNodeAsync("Question", "id", question.QuestionId, new Dictionary<string, object?>
        {
            ["id"] = question.QuestionId,
            ["scopeKey"] = question.ScopeKey,
            ["topic"] = question.Topic,
            ["prompt"] = question.Prompt,
            ["authorId"] = question.AuthorId,
            ["episodeId"] = question.EpisodeId,
            ["recordedAtMs"] = question.RecordedAtUnixMs,
        }, ct).ConfigureAwait(false);
    }

    private static void CollectClaims(
        string scopeKey, string episodeId, string authorId, string normTopic, string[] decisions, long recordedMs,
        IReadOnlyDictionary<string, string>? supersedesByClaimId, IReadOnlyDictionary<string, string>? answersByQuestionId,
        List<EpistemicClaim> claims, List<EpistemicEdge> edges)
    {
        foreach (var raw in decisions)
        {
            var statement = NormalizeText(raw);
            if (statement.Length == 0) { continue; }
            var claimId = DeterministicClaimId(scopeKey, normTopic, statement);
            claims.Add(new EpistemicClaim(claimId, scopeKey, normTopic, statement, authorId, episodeId, recordedMs));
            edges.Add(new EpistemicEdge(claimId, "Claim", EpistemicRelationKind.About, normTopic, "Topic", authorId, recordedMs));
            if (TryLookupTarget(supersedesByClaimId, claimId, statement, out var priorClaimId))
            {
                edges.Add(new EpistemicEdge(claimId, "Claim", EpistemicRelationKind.Replaces, priorClaimId, "Claim", authorId, recordedMs));
            }
            if (TryLookupTarget(answersByQuestionId, claimId, statement, out var questionId))
            {
                edges.Add(new EpistemicEdge(claimId, "Claim", EpistemicRelationKind.Answers, questionId, "Question", authorId, recordedMs));
            }
        }
    }

    private static void CollectQuestions(
        string scopeKey, string episodeId, string authorId, string normTopic, string[] openQuestions, long recordedMs,
        List<EpistemicQuestion> questions, List<EpistemicEdge> edges)
    {
        foreach (var raw in openQuestions)
        {
            var prompt = NormalizeText(raw);
            if (prompt.Length == 0) { continue; }
            var questionId = DeterministicQuestionId(scopeKey, normTopic, prompt);
            questions.Add(new EpistemicQuestion(questionId, scopeKey, normTopic, prompt, authorId, episodeId, recordedMs));
            edges.Add(new EpistemicEdge(questionId, "Question", EpistemicRelationKind.About, normTopic, "Topic", authorId, recordedMs));
        }
    }

    private static Task UpsertTopicAsync(IRelateGraph graph, string topic, CancellationToken ct)
        => string.IsNullOrWhiteSpace(topic)
            ? Task.CompletedTask
            : graph.UpsertNodeAsync("Topic", "id", topic, new Dictionary<string, object?> { ["id"] = topic, ["name"] = topic }, ct);

    private static string ToRelType(EpistemicRelationKind kind) => kind switch
    {
        EpistemicRelationKind.Supports => "SUPPORTS",
        EpistemicRelationKind.Replaces => "REPLACES",
        EpistemicRelationKind.Contradicts => "CONTRADICTS",
        EpistemicRelationKind.Answers => "ANSWERS",
        EpistemicRelationKind.About => "ABOUT",
        _ => "SUPPORTS",
    };

    private static bool TryLookupTarget(IReadOnlyDictionary<string, string>? map, string key1, string key2, out string target)
    {
        target = string.Empty;
        if (map is null) { return false; }
        return (map.TryGetValue(key1, out var v1) && !string.IsNullOrWhiteSpace(v1) && (target = v1).Length > 0)
            || (map.TryGetValue(key2, out var v2) && !string.IsNullOrWhiteSpace(v2) && (target = v2).Length > 0);
    }

    private static string NormalizeText(string? value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static string ComputeShortHash(string a, string b, string c)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{a.Trim().ToLowerInvariant()}|{b.Trim().ToLowerInvariant()}|{c.Trim().ToLowerInvariant()}"));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
    }

    private static string ComputeChangeHash(string scopeKey, List<EpistemicClaim> claims, List<EpistemicQuestion> questions, List<EpistemicEdge> edges)
    {
        var sb = new StringBuilder(scopeKey);
        foreach (var c in claims.OrderBy(static x => x.ClaimId, StringComparer.Ordinal)) { sb.Append('|').Append(c.ClaimId); }
        foreach (var q in questions.OrderBy(static x => x.QuestionId, StringComparer.Ordinal)) { sb.Append('|').Append(q.QuestionId); }
        foreach (var e in edges.OrderBy(static x => x.FromId, StringComparer.Ordinal).ThenBy(static x => x.ToId, StringComparer.Ordinal))
        { sb.Append('|').Append(e.FromId).Append('>').Append((int)e.Relation).Append('>').Append(e.ToId); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }
}
