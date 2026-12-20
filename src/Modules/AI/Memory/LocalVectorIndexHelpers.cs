using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.State;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(PersistedVectorRecord))]
internal sealed partial class LocalVectorJsonContext : JsonSerializerContext;

internal static partial class LocalVectorIndexHelpers
{
    internal static readonly VectorTag DefaultVectorTag = new(
        Encoder: "procrustes-384",
        ReaderRevision: 1,
        Representation: "aligned-384",
        Dimensions: ProcrustesCompassAligner.CanonicalDimensions,
        Fields: ["title", "text"]);

    internal static HashSet<string> TokenizeBilingual(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return tokens; }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) { _ = sb.Append(char.ToLowerInvariant(ch)); }
            else { FlushToken(sb, tokens); }
        }

        FlushToken(sb, tokens);
        return tokens;
    }

    internal static double ScoreLexical(HashSet<string> queryTokens, string title, string text)
    {
        if (queryTokens.Count == 0) { return 1.0; }
        var docTokens = TokenizeBilingual($"{title} {text}");
        if (docTokens.Count == 0) { return 0.0; }

        var matches = 0;
        foreach (var qt in queryTokens)
        {
            if (docTokens.Contains(qt)) { matches++; }
        }

        var coverage = (double)matches / queryTokens.Count;
        var titleBonus = HasTitleOverlap(queryTokens, title) ? 0.15 : 0.0;
        return Math.Min(1.0, coverage + titleBonus);
    }

    internal static VectorCompassEntry ToCompassEntry(VectorMemoryDocument doc)
    {
        var tag = doc.Tag ?? DefaultVectorTag with
        {
            Dimensions = doc.DenseVector is { Length: > 0 } dv ? dv.Length : DefaultVectorTag.Dimensions,
            Representation = doc.DenseVector is { Length: > 0 } dv2 ? $"aligned-{dv2.Length}" : DefaultVectorTag.Representation,
        };
        var meta = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["memoryId"] = string.IsNullOrWhiteSpace(doc.MemoryId) ? doc.Id : doc.MemoryId!,
            ["vectorTagEncoder"] = tag.Encoder,
            ["vectorTagRevision"] = tag.ReaderRevision.ToString(CultureInfo.InvariantCulture),
            ["vectorTagRepresentation"] = tag.Representation,
            ["vectorTagDimensions"] = tag.Dimensions.ToString(CultureInfo.InvariantCulture),
        };
        PopulateOptionalMetadata(meta, doc);
        return new VectorCompassEntry(doc.Id, doc.Kind, doc.Title, doc.Text, doc.DenseVector ?? [], doc.OccurredAt?.ToUnixTimeMilliseconds() ?? 0L, meta);
    }

    internal static VectorTag? ReconstructVectorTag(IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null || !metadata.TryGetValue("vectorTagRepresentation", out var rep) || string.IsNullOrWhiteSpace(rep))
        {
            return null;
        }

        var encoder = metadata.GetValueOrDefault("vectorTagEncoder") ?? DefaultVectorTag.Encoder;
        var revision = int.TryParse(metadata.GetValueOrDefault("vectorTagRevision"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rev)
            ? rev : DefaultVectorTag.ReaderRevision;
        var dimensions = int.TryParse(metadata.GetValueOrDefault("vectorTagDimensions"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dim)
            ? dim : DefaultVectorTag.Dimensions;
        return new VectorTag(encoder, revision, rep, dimensions, DefaultVectorTag.Fields);
    }

    internal static void PopulateOptionalMetadata(Dictionary<string, string> target, VectorMemoryDocument doc)
    {
        if (!string.IsNullOrWhiteSpace(doc.RecordingFileId)) { target["recordingFileId"] = doc.RecordingFileId; }
        if (!string.IsNullOrWhiteSpace(doc.MeetingEventRef)) { target["meetingEventRef"] = doc.MeetingEventRef; }
        if (doc.Participants is { Length: > 0 }) { target["participants"] = JsonSerializer.Serialize(doc.Participants, LocalVectorJsonContext.Default.StringArray); }
        if (!string.IsNullOrWhiteSpace(doc.Project)) { target["project"] = doc.Project; }
        if (!string.IsNullOrWhiteSpace(doc.Language)) { target["language"] = doc.Language; }
        if (!string.IsNullOrWhiteSpace(doc.ConversationId)) { target["conversationId"] = doc.ConversationId; }
        if (!string.IsNullOrWhiteSpace(doc.Speaker)) { target["speaker"] = doc.Speaker; }
        if (!string.IsNullOrWhiteSpace(doc.Trust)) { target["trust"] = doc.Trust; }
    }

    internal static string[]? ParseParticipantsMeta(string? raw, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }

        if (raw.StartsWith('['))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize(raw, LocalVectorJsonContext.Default.StringArray);
                if (parsed is { Length: > 0 }) { return parsed; }
            }
            catch (JsonException ex)
            {
                if (logger is not null) { LogParticipantsFallback(logger, ex); }
            }
        }

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? parts : null;
    }

    internal static PersonalMemoryHit? TryProjectHit(VectorCompassHit hit, PersonalMemorySearchRequest request)
    {
        var meta = hit.Metadata;
        if (!string.IsNullOrWhiteSpace(request.Project) && !string.Equals(meta?.GetValueOrDefault("project"), request.Project, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var participants = ParseParticipantsMeta(meta?.GetValueOrDefault("participants"));
        if (!string.IsNullOrWhiteSpace(request.Person)
            && (participants is null || !participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        var snippet = hit.Text.Length <= 240 ? hit.Text : hit.Text[..240] + "…";
        DateTimeOffset? occurredAt = hit.OccurredAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(hit.OccurredAtUnixMs) : null;
        return new PersonalMemoryHit(hit.EntryId, hit.Collection, hit.Kind, hit.Title, snippet, hit.Score, occurredAt,
            meta?.GetValueOrDefault("recordingFileId"), meta?.GetValueOrDefault("meetingEventRef"), participants,
            meta?.GetValueOrDefault("language"), meta?.GetValueOrDefault("memoryId") ?? hit.EntryId);
    }

    private static void FlushToken(StringBuilder sb, HashSet<string> tokens)
    {
        if (sb.Length >= 2) { _ = tokens.Add(sb.ToString()); }
        _ = sb.Clear();
    }

    private static bool HasTitleOverlap(HashSet<string> queryTokens, string title)
        => !string.IsNullOrWhiteSpace(title)
            && queryTokens.Count > 0
            && queryTokens.Any(qt => title.Contains(qt, StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Debug, Message = "Falling back to comma-split participants payload")]
    private static partial void LogParticipantsFallback(ILogger logger, Exception error);
}
