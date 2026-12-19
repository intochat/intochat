using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

[JsonConverter(typeof(ChangeSetJsonConverter))]
public sealed record ChangeSet
{
    private ChangeSet(
        CommitSha commit,
        RepoPath[] changedFiles,
        string hostRenderedDiff,
        int additions,
        int deletions)
    {
        Commit = commit;
        ChangedFiles = changedFiles;
        HostRenderedDiff = hostRenderedDiff;
        Additions = additions;
        Deletions = deletions;
    }

    public CommitSha Commit { get; }

    public RepoPath[] ChangedFiles { get; }

    public string HostRenderedDiff { get; }

    public int Additions { get; }

    public int Deletions { get; }

    public bool Equals(ChangeSet? other)
        => other is not null
        && Commit.Equals(other.Commit)
        && ChangedFiles.SequenceEqual(other.ChangedFiles)
        && string.Equals(HostRenderedDiff, other.HostRenderedDiff, StringComparison.Ordinal)
        && Additions == other.Additions
        && Deletions == other.Deletions;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Commit);
        foreach (var file in ChangedFiles) { hash.Add(file); }
        hash.Add(HostRenderedDiff, StringComparer.Ordinal);
        hash.Add(Additions);
        hash.Add(Deletions);
        return hash.ToHashCode();
    }

    public static ChangeSet Create(
        CommitSha commit,
        IEnumerable<RepoPath> changedFiles,
        string hostRenderedDiff,
        int additions,
        int deletions)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(changedFiles);
        ArgumentNullException.ThrowIfNull(hostRenderedDiff);
        ArgumentOutOfRangeException.ThrowIfNegative(additions);
        ArgumentOutOfRangeException.ThrowIfNegative(deletions);

        var normalized = changedFiles.Distinct().OrderBy(static p => p.Value, StringComparer.Ordinal).ToArray();
        return normalized.Length > 0
            ? new ChangeSet(commit, normalized, hostRenderedDiff, additions, deletions)
            : throw new ArgumentException("A ChangeSet must include at least one changed file.", nameof(changedFiles));
    }

    public static ChangeSet FromDiff(CommitSha commit, IEnumerable<RepoPath> changedFiles, string hostRenderedDiff)
    {
        ArgumentNullException.ThrowIfNull(hostRenderedDiff);
        var additions = 0;
        var deletions = 0;
        foreach (var line in hostRenderedDiff.Split('\n'))
        {
            if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal)) { continue; }
            if (line.StartsWith('+')) { additions++; }
            else if (line.StartsWith('-')) { deletions++; }
        }

        return Create(commit, changedFiles, hostRenderedDiff, additions, deletions);
    }

    internal sealed class ChangeSetJsonConverter : JsonConverter<ChangeSet>
    {
        public override ChangeSet? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException("Expected JSON object for ChangeSet."); }

            CommitSha? commit = null;
            List<RepoPath>? changedFiles = null;
            string? hostRenderedDiff = null;
            var additions = 0;
            var deletions = 0;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) { throw new JsonException("Expected property name in ChangeSet JSON object."); }
                var propName = reader.GetString() ?? string.Empty;
                if (!reader.Read()) { throw new JsonException($"Unexpected end of JSON reading ChangeSet property '{propName}'."); }
                ApplyProperty(ref reader, propName, ref commit, ref changedFiles, ref hostRenderedDiff, ref additions, ref deletions);
            }

            if (commit is null || changedFiles is null || hostRenderedDiff is null)
            {
                throw new JsonException("ChangeSet requires commit, changedFiles, and hostRenderedDiff.");
            }

            return Create(commit, [.. changedFiles], hostRenderedDiff, additions, deletions);
        }

        private static void ApplyProperty(
            ref Utf8JsonReader reader, string propName, ref CommitSha? commit,
            ref List<RepoPath>? changedFiles, ref string? hostRenderedDiff, ref int additions, ref int deletions)
        {
            switch (propName.ToUpperInvariant())
            {
                case "COMMIT" when reader.TokenType != JsonTokenType.Null:
                    commit = CommitSha.Parse(reader.GetString() ?? throw new JsonException("ChangeSet.commit must be a string."));
                    break;
                case "COMMIT": break;
                case "CHANGEDFILES": changedFiles = ReadChangedFiles(ref reader); break;
                case "HOSTRENDEREDDIFF": hostRenderedDiff = reader.TokenType == JsonTokenType.Null ? null : reader.GetString(); break;
                case "ADDITIONS": additions = reader.TokenType == JsonTokenType.Null ? 0 : reader.GetInt32(); break;
                case "DELETIONS": deletions = reader.TokenType == JsonTokenType.Null ? 0 : reader.GetInt32(); break;
                default: reader.Skip(); break;
            }
        }

        private static List<RepoPath>? ReadChangedFiles(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            if (reader.TokenType != JsonTokenType.StartArray) { throw new JsonException("ChangeSet.changedFiles must be a JSON array."); }

            List<RepoPath> files = [];
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                files.Add(RepoPath.Parse(reader.GetString() ?? throw new JsonException("ChangeSet.changedFiles entry must be a string.")));
            }

            return files;
        }

        public override void Write(Utf8JsonWriter writer, ChangeSet value, JsonSerializerOptions options)
        {
            var camel = options.PropertyNamingPolicy == JsonNamingPolicy.CamelCase;
            writer.WriteStartObject();
            writer.WriteString(camel ? "commit" : "Commit", value.Commit.Value);
            writer.WriteStartArray(camel ? "changedFiles" : "ChangedFiles");
            foreach (var file in value.ChangedFiles) { writer.WriteStringValue(file.Value); }
            writer.WriteEndArray();
            writer.WriteString(camel ? "hostRenderedDiff" : "HostRenderedDiff", value.HostRenderedDiff);
            writer.WriteNumber(camel ? "additions" : "Additions", value.Additions);
            writer.WriteNumber(camel ? "deletions" : "Deletions", value.Deletions);
            writer.WriteEndObject();
        }
    }
}
