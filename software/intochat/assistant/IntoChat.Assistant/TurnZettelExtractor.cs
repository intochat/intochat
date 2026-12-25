using IntoChat.Modules.AI.Memory;

namespace IntoChat.Assistant;

public sealed record TurnZettelCaptureRequest(
    string ConversationId,
    string RunId,
    string AgentId,
    string? UserText,
    string? ReplyText,
    string Scope = "owner");

public sealed record TurnZettelCaptureResult(
    bool RecordedTurn,
    string[] SavedMemoryIds);

public sealed class TurnZettelExtractor
{
    private static readonly string[] SentenceSeparators = ["\r\n", "\n", "\r", ". ", "! ", "? ", "; "];

    private static readonly (string Prefix, string Kind, int Importance)[] ExtractionPatterns =
    [
        ("always ", "rule", 9),
        ("never ", "rule", 9),
        ("i prefer ", "preference", 8),
        ("prefer ", "preference", 8),
        ("we decided ", "fact", 8),
        ("decided ", "fact", 8),
        ("remember that ", "fact", 8),
        ("remember ", "fact", 8)
    ];

    public async Task<TurnZettelCaptureResult> CaptureAsync(
        IBrainMemory? memory,
        TurnZettelCaptureRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (memory is null)
        {
            return new TurnZettelCaptureResult(false, []);
        }

        var scope = string.IsNullOrWhiteSpace(request.Scope) ? "owner" : request.Scope.Trim();

        await memory.RecordSettledTurn(
            conversationId: request.ConversationId,
            runId: request.RunId,
            agentId: request.AgentId,
            userText: request.UserText,
            replyText: request.ReplyText,
            memoryScopeKey: scope,
            ct: cancellationToken).ConfigureAwait(false);

        var candidates = ExtractAtomicCandidates(request.UserText);
        if (candidates.Count == 0)
        {
            return new TurnZettelCaptureResult(true, []);
        }

        var savedIds = new List<string>(candidates.Count);
        foreach (var (subject, text, kind, importance) in candidates)
        {
            var id = await memory.RememberFactOrRule(
                subject: subject,
                text: text,
                kind: kind,
                scope: scope,
                importance: importance,
                ct: cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(id))
            {
                savedIds.Add(id);
            }
        }

        return new TurnZettelCaptureResult(true, savedIds.ToArray());
    }

    public static IReadOnlyList<(string Subject, string Text, string Kind, int Importance)> ExtractAtomicCandidates(
        string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var results = new List<(string Subject, string Text, string Kind, int Importance)>();
        var segments = text.Split(SentenceSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var raw in segments)
        {
            var segment = raw.TrimEnd('.', '!', '?', ';');
            if (segment.Length < 8) { continue; }

            foreach (var (prefix, kind, importance) in ExtractionPatterns)
            {
                if (!segment.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var subject = BuildSubject(segment, kind);
                results.Add((subject, segment, kind, importance));
                break;
            }
        }

        return results;
    }

    private static string BuildSubject(string statement, string kind)
    {
        var trimmed = statement.Trim();
        var subjectBody = trimmed.Length <= 48 ? trimmed : string.Concat(trimmed.AsSpan(0, 45), "...");
        return $"{kind}: {subjectBody}";
    }
}
