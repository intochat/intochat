using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Pure parsing and projection rules for Slack/Discord-style sub-threads (<c>ThreadRootEntryId</c>
/// &amp; <c>ThreadReplyCount</c>), <c>@user</c> / <c>@role</c> / <c>@here</c> / <c>@ino</c> mention classification,
/// and inline <see cref="RichEmbedDto"/> extraction (<c>.intochatskill</c>, polls, CI runs, code patches).
/// </summary>
internal static partial class ChatMentionAndEmbedParser
{
    public sealed record ParsedMentions(
        string[] AllHandles,
        string[] UserOrAgentHandles,
        SpaceRole[] MentionedRoles,
        bool MentionsHere,
        bool MentionsIno);

    [GeneratedRegex(@"\[intochatskill:([^\]|]+)\|([^\]|]*)\|(\d+)\|([^\]|]+)\|([^\]]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex SkillBundleTag();

    [GeneratedRegex(@"\[poll:([^\]|]+)\|([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex PollTag();

    [GeneratedRegex(@"\[ci-run:([^\]|]+)\|([^\]|]+)\|([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex CiRunTag();

    public static ParsedMentions ParseMentions(string? text)
    {
        var handles = SharedRoomAgentPolicy.ExtractMentions(text);
        if (handles.Length == 0)
        {
            return new ParsedMentions([], [], [], MentionsHere: false, MentionsIno: false);
        }

        var users = new List<string>();
        var roles = new List<SpaceRole>();
        var mentionsHere = false;
        var mentionsIno = false;

        foreach (var raw in handles)
        {
            if (string.Equals(raw, "here", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "channel", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "everyone", StringComparison.OrdinalIgnoreCase))
            {
                mentionsHere = true;
                continue;
            }

            if (string.Equals(raw, "ino", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, SharedRoomAgentPolicy.DefaultRoomAgentId, StringComparison.OrdinalIgnoreCase))
            {
                mentionsIno = true;
                users.Add(raw);
                continue;
            }

            if (Enum.TryParse<SpaceRole>(raw, ignoreCase: true, out var parsedRole))
            {
                if (!roles.Contains(parsedRole))
                {
                    roles.Add(parsedRole);
                }
                continue;
            }

            users.Add(raw);
        }

        return new ParsedMentions(
            AllHandles: handles,
            UserOrAgentHandles: [.. users],
            MentionedRoles: [.. roles],
            MentionsHere: mentionsHere,
            MentionsIno: mentionsIno);
    }

    public static (string CleanText, RichEmbedDto[]? Embeds) ExtractEmbeds(string? rawText, AttachmentRef[]? attachments = null)
    {
        if (string.IsNullOrEmpty(rawText) && (attachments is null || attachments.Length == 0))
        {
            return (rawText ?? string.Empty, null);
        }

        var text = rawText ?? string.Empty;
        var embeds = new List<RichEmbedDto>();

        foreach (Match m in SkillBundleTag().Matches(text))
        {
            var skillId = m.Groups[1].Value.Trim();
            var sha = m.Groups[2].Value.Trim();
            _ = long.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);
            var title = m.Groups[4].Value.Trim();
            var summary = m.Groups[5].Value.Trim();
            embeds.Add(new RichEmbedDto(
                Kind: RichEmbedKind.SkillBundle,
                Title: title,
                Subtitle: summary.Length > 0 ? summary : "Verified .intochatskill workflow",
                TargetId: skillId,
                CasSha256: sha.Length > 0 ? sha : null,
                LanguageOrMime: "application/vnd.intochat.skill+json",
                SizeBytes: size > 0 ? size : null));
        }

        text = SkillBundleTag().Replace(text, string.Empty).Trim();

        foreach (Match m in PollTag().Matches(text))
        {
            var question = m.Groups[1].Value.Trim();
            var optionsRaw = m.Groups[2].Value.Trim();
            embeds.Add(new RichEmbedDto(
                Kind: RichEmbedKind.Poll,
                Title: question,
                Subtitle: optionsRaw.Replace(';', '·'),
                PayloadJson: optionsRaw));
        }

        text = PollTag().Replace(text, string.Empty).Trim();

        foreach (Match m in CiRunTag().Matches(text))
        {
            var runId = m.Groups[1].Value.Trim();
            var workflow = m.Groups[2].Value.Trim();
            var status = m.Groups[3].Value.Trim();
            embeds.Add(new RichEmbedDto(
                Kind: RichEmbedKind.CiRun,
                Title: workflow,
                Subtitle: status,
                TargetId: runId));
        }

        text = CiRunTag().Replace(text, string.Empty).Trim();

        if (attachments is { Length: > 0 })
        {
            foreach (var att in attachments)
            {
                if (!string.IsNullOrWhiteSpace(att.Sha256)
                    && att.FileName.EndsWith(".intochatskill", StringComparison.OrdinalIgnoreCase))
                {
                    embeds.Add(new RichEmbedDto(
                        Kind: RichEmbedKind.SkillBundle,
                        Title: att.FileName,
                        Subtitle: "Attached .intochatskill bundle",
                        TargetId: att.Id,
                        CasSha256: att.Sha256,
                        LanguageOrMime: att.MediaType,
                        SizeBytes: att.SizeBytes));
                }
            }
        }

        var display = text.Length > 0
            ? text
            : (embeds.Count > 0 ? embeds[0].Title : string.Empty);
        return (display, embeds.Count > 0 ? [.. embeds] : null);
    }

    public static ChatMessageDto[] ApplySubThreadHierarchy(IReadOnlyList<ChatMessageDto> ordered)
    {
        if (ordered.Count == 0)
        {
            return [];
        }

        var parentById = new Dictionary<string, string?>(ordered.Count, StringComparer.Ordinal);
        foreach (var m in ordered)
        {
            parentById[m.EntryId] = m.ReplyToEntryId;
        }

        string? ResolveRoot(string? replyTo)
        {
            if (string.IsNullOrWhiteSpace(replyTo))
            {
                return null;
            }

            var current = replyTo.Trim();
            var hops = 0;
            while (hops++ < 32 && parentById.TryGetValue(current, out var parent) && !string.IsNullOrWhiteSpace(parent))
            {
                current = parent.Trim();
            }

            return current;
        }

        var rootByEntry = new Dictionary<string, string?>(ordered.Count, StringComparer.Ordinal);
        var replyCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var m in ordered)
        {
            var root = ResolveRoot(m.ReplyToEntryId);
            rootByEntry[m.EntryId] = root;
            if (!m.Deleted && !string.IsNullOrWhiteSpace(root))
            {
                replyCounts[root] = replyCounts.GetValueOrDefault(root) + 1;
            }
        }

        var result = new ChatMessageDto[ordered.Count];
        for (var i = 0; i < ordered.Count; i++)
        {
            var msg = ordered[i];
            var root = rootByEntry[msg.EntryId];
            var count = replyCounts.GetValueOrDefault(msg.EntryId);
            result[i] = (root is not null || count > 0)
                ? msg with { ThreadRootEntryId = root, ThreadReplyCount = count }
                : msg;
        }

        return result;
    }
}
