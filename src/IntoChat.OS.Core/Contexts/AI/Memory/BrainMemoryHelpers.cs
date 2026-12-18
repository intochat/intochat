using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>Stateless projection and merging helpers for <see cref="BrainMemoryNeuron"/>.</summary>
internal static class BrainMemoryHelpers
{
    public static BrainMemoryHit[] MergeSearchHits(
        PersonalMemoryHit[] archive,
        MemorySearchHit[] memory,
        int limit)
    {
        var merged = new List<BrainMemoryHit>(limit * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hit in archive)
        {
            var id = !string.IsNullOrWhiteSpace(hit.MemoryId) ? hit.MemoryId : hit.Id;
            if (seen.Add(id))
            {
                merged.Add(new BrainMemoryHit(id, hit.Kind, hit.Title, hit.Snippet, hit.Score, hit.OccurredAt));
            }
        }

        foreach (var hit in memory)
        {
            if (seen.Add(hit.Ref))
            {
                merged.Add(new BrainMemoryHit(hit.Ref, hit.Kind, hit.Scope, hit.Snippet, hit.Score, hit.RecordedAt));
            }
        }

        return [.. merged
            .OrderByDescending(static h => h.Score)
            .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
            .Take(limit)];
    }

    public static string FormatArchiveBody(MemoryEntryRecord entry)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(entry.Summary))
        {
            sb.AppendLine(entry.Summary.Trim());
        }

        if (entry.Transcript is { Length: > 0 } transcript)
        {
            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            foreach (var u in transcript.Take(32))
            {
                sb.Append('[').Append(u.OccurredAt.ToString("HH:mm")).Append(' ').Append(u.SpeakerName).Append("]: ").AppendLine(u.Text);
            }
        }

        return sb.ToString().Trim();
    }

    public static MemoryEpisodeInput? BuildDailyArchiveEpisode(
        string ownerName,
        string conversationId,
        string runId,
        string agent,
        string? userText,
        string? replyText,
        DateTimeOffset now)
    {
        var chunks = new List<MemoryTurnChunkInput>(2);
        if (!string.IsNullOrWhiteSpace(userText))
        {
            chunks.Add(new MemoryTurnChunkInput($"turn-u-{runId}", ownerName, ownerName, IsOwner: true, userText.Trim(), now));
        }

        if (!string.IsNullOrWhiteSpace(replyText))
        {
            chunks.Add(new MemoryTurnChunkInput($"turn-a-{runId}", agent, agent, IsOwner: false, replyText.Trim(), now));
        }

        if (chunks.Count == 0)
        {
            return null;
        }

        var dailyEpisodeId = $"daily-{conversationId}-{now:yyyy-MM-dd}";
        return new MemoryEpisodeInput(
            EpisodeId: dailyEpisodeId,
            ConversationId: conversationId,
            Kind: MemorySourceKind.AssistantChat,
            Trust: MemoryTrustLevel.OwnerDirect,
            Title: $"Chat with {agent} ({now:yyyy-MM-dd})",
            StartedAt: now,
            EndedAt: now,
            Participants: [ownerName, agent],
            Chunks: [.. chunks]);
    }
}
