using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

internal readonly record struct TranscriptChunkWindow(string Text, DateTimeOffset At, string PrimarySpeaker);

internal static partial class EpisodeTranscriptDistiller
{
    private const int MaxChunkChars = 1_800;

    public static List<TranscriptChunkWindow> BuildChunkWindows(IReadOnlyList<MemoryTurnChunkInput> chunks)
    {
        var result = new List<TranscriptChunkWindow>();
        var sb = new StringBuilder();
        var windowAt = chunks[0].OccurredAt;
        var primarySpeaker = ResolveSpeaker(chunks[0]);

        foreach (var chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            var speaker = ResolveSpeaker(chunk);
            var line = $"[{chunk.OccurredAt:HH:mm} {speaker}]: {chunk.Text.Trim()}";
            if (sb.Length > 0 && sb.Length + line.Length + 1 > MaxChunkChars)
            {
                result.Add(new(sb.ToString().TrimEnd(), windowAt, primarySpeaker));
                sb.Clear();
                windowAt = chunk.OccurredAt;
                primarySpeaker = speaker;
            }
            sb.AppendLine(line);
        }

        if (sb.Length > 0)
        {
            result.Add(new(sb.ToString().TrimEnd(), windowAt, primarySpeaker));
        }

        return result;
    }

    public static string BuildStructuredSummary(
        MemoryEpisodeInput episode,
        string[] participants,
        string[] decisions,
        string[] actions)
    {
        var sb = new StringBuilder();
        sb.Append(episode.Title).Append(" (").Append(episode.StartedAt.ToString("yyyy-MM-dd HH:mm")).Append(')');
        if (participants.Length > 0)
        {
            sb.Append(" · Participants: ").Append(string.Join(", ", participants));
        }
        sb.AppendLine();

        foreach (var chunk in episode.Chunks.Take(12))
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            var text = chunk.Text.Trim();
            if (text.Length > 220) { text = text[..220] + "…"; }
            sb.Append("- ").Append(ResolveSpeaker(chunk)).Append(": ").AppendLine(text);
        }

        if (decisions.Length > 0)
        {
            sb.Append("Decisions: ").AppendLine(string.Join("; ", decisions));
        }
        if (actions.Length > 0)
        {
            sb.Append("Action items: ").AppendLine(string.Join("; ", actions));
        }

        return sb.ToString().Trim();
    }

    public static string[] ExtractOwnerPreferences(IEnumerable<MemoryTurnChunkInput> chunks)
    {
        var list = new List<string>();
        foreach (var chunk in chunks)
        {
            if (!chunk.IsOwner || string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            foreach (var sentence in SplitSentences(chunk.Text))
            {
                if (PreferenceCueRegex().IsMatch(sentence)
                    && sentence.Length is >= 10 and <= 240
                    && !list.Contains(sentence, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(sentence);
                }
            }
        }
        return [.. list];
    }

    public static string[] ExtractDecisions(IEnumerable<MemoryTurnChunkInput> chunks)
        => ExtractAttributedSentences(chunks, DecisionCueRegex());

    public static string[] ExtractActions(IEnumerable<MemoryTurnChunkInput> chunks)
        => ExtractAttributedSentences(chunks, ActionCueRegex());

    public static string[] NormalizeParticipants(string[]? explicitList, params string[] extra)
        => [.. (explicitList ?? [])
            .Concat(extra)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    public static string ResolveSpeaker(MemoryTurnChunkInput chunk)
        => string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();

    public static string ToKindTag(MemorySourceKind kind) => kind switch
    {
        MemorySourceKind.AssistantChat => "assistant_chat",
        MemorySourceKind.FriendChat => "friend_chat",
        MemorySourceKind.VoiceVideoCall => "call",
        MemorySourceKind.PlaudRecording => "recording",
        MemorySourceKind.CalendarMeeting => "meeting",
        _ => "episode",
    };

    public static string ToTrustTag(MemoryTrustLevel trust) => trust switch
    {
        MemoryTrustLevel.OwnerDirect => "owner_direct",
        MemoryTrustLevel.SharedParticipant => "shared_participant",
        _ => "imported_history",
    };

    public static string DeterministicId(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexStringLower(bytes[..16]);
    }

    private static string[] ExtractAttributedSentences(IEnumerable<MemoryTurnChunkInput> chunks, Regex cueRegex)
    {
        var list = new List<string>();
        foreach (var chunk in chunks)
        {
            if (string.IsNullOrWhiteSpace(chunk.Text)) { continue; }
            foreach (var sentence in SplitSentences(chunk.Text))
            {
                if (cueRegex.IsMatch(sentence) && sentence.Length is >= 10 and <= 240)
                {
                    var attributed = $"{ResolveSpeaker(chunk)}: {sentence}";
                    if (!list.Contains(attributed, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(attributed);
                    }
                }
            }
        }
        return [.. list.Take(10)];
    }

    private static IEnumerable<string> SplitSentences(string text)
        => text.Split(['\n', '\r', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [GeneratedRegex(@"\b(?:i prefer|my preference|i always|please always|never use|i work on|my role is|remember that i|я предпочитаю|мне нравится|запомни что я|я работаю над)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PreferenceCueRegex();

    [GeneratedRegex(@"\b(?:we decided|let's go with|agreed to|decision:|решили|договорились)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DecisionCueRegex();

    [GeneratedRegex(@"\b(?:i will|i'll|todo:|action item:|need to send|follow up|я отправлю|я сделаю|нужно сделать)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ActionCueRegex();
}
