using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>OpenTelemetry instrumentation source for IntoChat personal &amp; knowledge memory operations.</summary>
public static class MemoryTelemetry
{
    public const string SourceName = "IntoChat.Memory";
    public static readonly ActivitySource Source = new(SourceName);
}

/// <summary>
/// Canonical Domain-Driven Design memory graph projector &amp; ontology helper over <see cref="IRelateGraph"/>.
/// Unifies Calendar meetings, Plaud recordings, LiveKit calls, 1:1 &amp; shared chat episodes, collaborators,
/// organizations, topics, decisions, open commitments, and bitemporal <c>[:SUPERSEDES]</c> rules/facts.
/// </summary>
internal static partial class MemoryGraphOntology
{
    private static readonly HashSet<string> PublicEmailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com",
        "icloud.com", "me.com", "mac.com", "yahoo.com", "proton.me", "protonmail.com",
        "yandex.ru", "yandex.com", "mail.ru", "ukr.net", "i.ua",
        "group.calendar.google.com", "resource.calendar.google.com", "calendar.google.com",
        "example.com", "example.org", "test.local", "localhost",
    };

    private static readonly HashSet<string> NoiseMeetingTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "lunch", "no book", "booked", "busy", "focus", "focus time", "hold", "block", "blocked",
        "out of office", "ooo", "dns", "do not schedule", "commute", "break", "personal",
    };

    private static readonly HashSet<string> GenericSpeakerLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "speaker", "speaker 1", "speaker 2", "speaker 3", "speaker 4", "speaker 5", "speaker 6",
        "unknown", "you", "assistant", "user", "agent",
    };

    /// <summary>Returns true when a calendar title represents a personal calendar block rather than a real meeting.</summary>
    public static bool IsNoiseCalendarBlock(string? title, int attendeeCount)
    {
        if (attendeeCount > 1)
        {
            return false;
        }
        var clean = (title ?? string.Empty).Trim();
        return clean.Length == 0 || NoiseMeetingTitles.Contains(clean);
    }

    /// <summary>Normalizes a person identifier (email, display name, or handle) into canonical key, display name, email, and organization.</summary>
    public static (string Key, string Name, string? Email, string? Organization)? ParseParticipant(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim().Trim('"', '\'', '<', '>');
        if (trimmed.Length == 0 || GenericSpeakerLabels.Contains(trimmed))
        {
            return null;
        }

        // Format: "Display Name <email@domain.com>" or "email@domain.com|Display Name"
        string? email = null;
        string? displayName = null;

        var pipeIdx = trimmed.IndexOf('|', StringComparison.Ordinal);
        if (pipeIdx > 0)
        {
            var left = trimmed[..pipeIdx].Trim();
            var right = trimmed[(pipeIdx + 1)..].Trim();
            if (left.Contains('@', StringComparison.Ordinal))
            {
                email = left.ToLowerInvariant();
                displayName = right.Length > 0 ? right : null;
            }
            else if (right.Contains('@', StringComparison.Ordinal))
            {
                email = right.ToLowerInvariant();
                displayName = left.Length > 0 ? left : null;
            }
        }
        else if (trimmed.Contains('<', StringComparison.Ordinal) && trimmed.EndsWith('>'))
        {
            var lt = trimmed.IndexOf('<', StringComparison.Ordinal);
            displayName = trimmed[..lt].Trim();
            email = trimmed[(lt + 1)..^1].Trim().ToLowerInvariant();
        }
        else if (trimmed.Contains('@', StringComparison.Ordinal) && !trimmed.StartsWith('@'))
        {
            email = trimmed.ToLowerInvariant();
        }
        else
        {
            displayName = trimmed.TrimStart('@');
        }

        if (email is not null && email.EndsWith("calendar.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var derivedName = !string.IsNullOrWhiteSpace(displayName)
            ? displayName!
            : HumanizeEmailLocalPart(email!);
        var key = !string.IsNullOrWhiteSpace(email)
            ? email!
            : "person:" + Slugify(derivedName);
        var org = InferOrganizationFromEmail(email);

        return (key, derivedName, email, org);
    }

    public static string? InferOrganizationFromEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var at = email.LastIndexOf('@');
        if (at < 0 || at == email.Length - 1)
        {
            return null;
        }

        var domain = email[(at + 1)..].Trim().ToLowerInvariant();
        if (PublicEmailDomains.Contains(domain))
        {
            return null;
        }

        var firstLabel = domain.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstLabel) || firstLabel.Length < 2)
        {
            return null;
        }

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(firstLabel.Replace('-', ' '));
    }

    /// <summary>Extracts canonical topic/project tags from titles and summaries without requiring an LLM call.</summary>
    public static string[] ExtractTopics(string? title, string? text, int maxTopics = 5)
    {
        var combined = $"{title} {text}".Trim();
        if (combined.Length == 0)
        {
            return [];
        }

        var topics = new List<string>();
        foreach (Match m in AcronymOrProjectRegex().Matches(title ?? string.Empty))
        {
            var val = m.Value.Trim();
            if (val.Length is >= 3 and <= 32 && !TopicStopWords.Contains(val) && !topics.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                topics.Add(val);
                if (topics.Count >= maxTopics) { return [.. topics]; }
            }
        }

        foreach (Match m in HashtagOrRepoRegex().Matches(combined))
        {
            var val = m.Groups[1].Value.Trim();
            if (val.Length is >= 3 and <= 32 && !TopicStopWords.Contains(val) && !topics.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                topics.Add(val);
                if (topics.Count >= maxTopics) { return [.. topics]; }
            }
        }

        return [.. topics];
    }

    /// <summary>
    /// Extracts structured markdown action items (including Plaud <c>## Action Items</c> / <c>### @Owner</c> sections)
    /// and spoken commitment cues.
    /// </summary>
    public static (string? Assignee, string Text)[] ExtractStructuredActionItems(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        var results = new List<(string? Assignee, string Text)>();
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var inActionsSection = false;
        string? currentOwner = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { continue; }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var heading = line[3..].Trim();
                inActionsSection = heading.Contains("action", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("next step", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("todo", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("follow-up", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("задач", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("шаг", StringComparison.OrdinalIgnoreCase);
                currentOwner = null;
                continue;
            }

            if (inActionsSection && line.StartsWith("### ", StringComparison.Ordinal))
            {
                currentOwner = line[4..].Trim().TrimStart('@').Trim(':', '*', ' ');
                if (currentOwner.Length == 0 || GenericSpeakerLabels.Contains(currentOwner))
                {
                    currentOwner = null;
                }
                continue;
            }

            if (inActionsSection && (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)))
            {
                var item = line[2..].Trim();
                if (item.StartsWith("[ ]", StringComparison.Ordinal) || item.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
                {
                    item = item[3..].Trim();
                }

                if (item.Length is >= 8 and <= 320 && !results.Any(existing => string.Equals(existing.Text, item, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add((currentOwner, item));
                    if (results.Count >= 16) { break; }
                }
            }
        }

        return [.. results];
    }

    /// <summary>
    /// Groups <see cref="MemoryEntity"/> and <see cref="MemoryLink"/> arrays by label/relationship type and executes
    /// batched parameterized Cypher 25 <c>UNWIND</c> statements instead of N serial FFI round-trips.
    /// </summary>
    public static async Task<int> ExecuteBatchedGraphWriteAsync(
        IRelateGraph graph,
        IReadOnlyList<MemoryEntity> entities,
        IReadOnlyList<MemoryLink> links,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        using var activity = MemoryTelemetry.Source.StartActivity("memory.graph.batch_link");
        activity?.SetTag("memory.entities_count", entities.Count);
        activity?.SetTag("memory.links_count", links.Count);

        var written = 0;

        foreach (var group in entities.GroupBy(static e => (e.Kind, e.KeyProperty)))
        {
            ValidateCypherIdentifier(group.Key.Kind);
            ValidateCypherIdentifier(group.Key.KeyProperty);

            var rows = new List<Dictionary<string, object?>>(group.Count());
            foreach (var entity in group)
            {
                var props = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (entity.Properties is not null)
                {
                    foreach (var (k, v) in entity.Properties)
                    {
                        if (v is not null)
                        {
                            props[k] = v;
                        }
                    }
                }
                props[group.Key.KeyProperty] = entity.KeyValue;
                rows.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["key"] = entity.KeyValue,
                    ["props"] = props,
                });
            }

            var cypher = $"UNWIND $rows AS row MERGE (n:{group.Key.Kind} {{{group.Key.KeyProperty}: row.key}}) SET n += row.props";
            var res = await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false);
            RequireSucceeded(res, $"batch nodes {group.Key.Kind}");
            written += rows.Count;
        }

        foreach (var group in links.GroupBy(static l => (l.FromKind, l.FromKeyProperty, l.RelationType, l.ToKind, l.ToKeyProperty)))
        {
            ValidateCypherIdentifier(group.Key.FromKind);
            ValidateCypherIdentifier(group.Key.FromKeyProperty);
            ValidateCypherIdentifier(group.Key.RelationType);
            ValidateCypherIdentifier(group.Key.ToKind);
            ValidateCypherIdentifier(group.Key.ToKeyProperty);

            var rows = group.Select(static l => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fromKey"] = l.FromKeyValue,
                ["toKey"] = l.ToKeyValue,
            }).ToList();

            var cypher =
                $"UNWIND $rows AS row " +
                $"MERGE (a:{group.Key.FromKind} {{{group.Key.FromKeyProperty}: row.fromKey}}) " +
                $"MERGE (b:{group.Key.ToKind} {{{group.Key.ToKeyProperty}: row.toKey}}) " +
                $"MERGE (a)-[:{group.Key.RelationType}]->(b)";

            var res = await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false);
            RequireSucceeded(res, $"batch relationship {group.Key.RelationType}");
            written += rows.Count;
        }

        return written;
    }

    /// <summary>
    /// Records a rule, preference, or durable fact in RelateDB using the official <c>[:SUPERSEDES]</c> lineage pattern
    /// so older beliefs remain auditable while active queries select <c>WHERE NOT ()-[:SUPERSEDES]->(n)</c>.
    /// </summary>
    public static async Task UpsertSupersededMemoryNodeAsync(
        IRelateGraph graph,
        string label,
        string scope,
        string nodeId,
        string subject,
        string body,
        string trust,
        int importance,
        DateTimeOffset recordedAt,
        CancellationToken ct = default)
    {
        ValidateCypherIdentifier(label);
        var cleanSubject = subject.Trim();
        var cypher = $$"""
            MERGE (t:Topic {name: $subject})
            WITH t
            OPTIONAL MATCH (prev:{{label}} {scope: $scope, subjectLower: $subjectLower})
            WHERE prev.id <> $id AND NOT ()-[:SUPERSEDES]->(prev)
            MERGE (curr:{{label}} {id: $id})
            SET curr.scope = $scope,
                curr.subject = $subject,
                curr.subjectLower = $subjectLower,
                curr.text = $body,
                curr.trust = $trust,
                curr.importance = $importance,
                curr.recordedAt = $recordedAt,
                curr.recordedAtMs = $recordedAtMs
            MERGE (curr)-[:ABOUT]->(t)
            FOREACH (old IN CASE WHEN prev IS NULL THEN [] ELSE [prev] END |
                MERGE (curr)-[:SUPERSEDES]->(old))
            """;

        await graph.Mutate(cypher, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = $"{scope}:{nodeId}",
            ["scope"] = scope,
            ["subject"] = cleanSubject,
            ["subjectLower"] = cleanSubject.ToLowerInvariant(),
            ["body"] = body,
            ["trust"] = trust,
            ["importance"] = importance,
            ["recordedAt"] = recordedAt.ToString("O"),
            ["recordedAtMs"] = recordedAt.ToUnixTimeMilliseconds(),
        }, ct).ConfigureAwait(false);
    }

    public static string DeterministicId(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexStringLower(bytes[..16]);
    }

    private static string HumanizeEmailLocalPart(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        var local = at > 0 ? email[..at] : email;
        var cleaned = local.Replace('.', ' ').Replace('_', ' ').Replace('-', ' ').Trim();
        return cleaned.Length == 0 ? email : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned);
    }

    private static string Slugify(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }
        return sb.ToString().Trim('-');
    }

    private static void RequireSucceeded(RelateQueryResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Memory graph update failed for {what}: {result.Error}");
        }
    }

    private static void ValidateCypherIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || (!char.IsAsciiLetter(value[0]) && value[0] != '_'))
        {
            throw new ArgumentException($"Invalid Cypher identifier '{value}'.", nameof(value));
        }
        for (var i = 1; i < value.Length; i++)
        {
            var ch = value[i];
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_')
            {
                throw new ArgumentException($"Invalid Cypher identifier '{value}'.", nameof(value));
            }
        }
    }

    private static readonly HashSet<string> TopicStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "The", "And", "For", "With", "From", "Into", "Daily", "Weekly", "Monthly", "Sync", "Call",
        "Meeting", "Review", "Check", "Update", "Notes", "Task", "Chat", "Team", "Work", "Session",
        "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Interview", "Intro", "Follow",
    };

    [GeneratedRegex(@"\b(?:[A-Z]{2,10}|[A-Z][a-z]+(?:[A-Z][a-z0-9]+)+|(?:Salesforce|Qdrant|RelateDB|Orleans|LiveKit|Flutter|Aspire|Muncly|Plaud|Postgres|ClickHouse))\b", RegexOptions.CultureInvariant)]
    private static partial Regex AcronymOrProjectRegex();

    [GeneratedRegex(@"(?:#|repo:|project:|topic:)([A-Za-z0-9_\-]{3,32})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HashtagOrRepoRegex();
}
