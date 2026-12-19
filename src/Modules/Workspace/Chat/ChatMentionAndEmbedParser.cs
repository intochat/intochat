using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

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
        if (handles.Length == 0) { return new ParsedMentions([], [], [], MentionsHere: false, MentionsIno: false); }

        var users = new List<string>();
        var roles = new List<SpaceRole>();
        var mentionsHere = false;
        var mentionsIno = false;

        foreach (var raw in handles)
        {
            if (IsHereToken(raw)) { mentionsHere = true; continue; }
            if (IsInoToken(raw)) { mentionsIno = true; users.Add(raw); continue; }
            if (Enum.TryParse<SpaceRole>(raw, ignoreCase: true, out var parsedRole))
            {
                if (!roles.Contains(parsedRole)) { roles.Add(parsedRole); }
                continue;
            }
            users.Add(raw);
        }

        return new ParsedMentions(handles, [.. users], [.. roles], mentionsHere, mentionsIno);
    }

    public static (string CleanText, RichEmbedDto[]? Embeds) ExtractEmbeds(string? rawText, AttachmentRef[]? attachments = null)
    {
        if (string.IsNullOrEmpty(rawText) && (attachments is null || attachments.Length == 0))
        {
            return (rawText ?? string.Empty, null);
        }

        var text = rawText ?? string.Empty;
        var embeds = new List<RichEmbedDto>();
        text = ExtractSkillTagEmbeds(text, embeds);
        text = ExtractPollTagEmbeds(text, embeds);
        text = ExtractCiRunTagEmbeds(text, embeds);
        AppendAttachmentEmbeds(attachments, embeds);

        var display = text.Length > 0 ? text : (embeds.Count > 0 ? embeds[0].Title : string.Empty);
        return (display, embeds.Count > 0 ? [.. embeds] : null);
    }

    public static ChatMessageDto[] ApplySubThreadHierarchy(IReadOnlyList<ChatMessageDto> ordered)
    {
        if (ordered.Count == 0) { return []; }
        var parentById = ordered.ToDictionary(static m => m.EntryId, static m => m.ReplyToEntryId, StringComparer.Ordinal);
        var rootByEntry = new Dictionary<string, string?>(ordered.Count, StringComparer.Ordinal);
        var replyCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var m in ordered)
        {
            var root = ResolveRoot(parentById, m.ReplyToEntryId);
            rootByEntry[m.EntryId] = root;
            if (!m.Deleted && !string.IsNullOrWhiteSpace(root)) { replyCounts[root] = replyCounts.GetValueOrDefault(root) + 1; }
        }

        return ordered.Select(msg =>
        {
            var root = rootByEntry[msg.EntryId];
            var count = replyCounts.GetValueOrDefault(msg.EntryId);
            return (root is not null || count > 0) ? msg with { ThreadRootEntryId = root, ThreadReplyCount = count } : msg;
        }).ToArray();
    }

    private static bool IsHereToken(string raw)
        => string.Equals(raw, "here", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "channel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "everyone", StringComparison.OrdinalIgnoreCase);

    private static bool IsInoToken(string raw)
        => string.Equals(raw, "ino", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, SharedRoomAgentPolicy.DefaultRoomAgentId, StringComparison.OrdinalIgnoreCase);

    private static string ExtractSkillTagEmbeds(string text, List<RichEmbedDto> embeds)
    {
        foreach (Match m in SkillBundleTag().Matches(text))
        {
            _ = long.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);
            var sha = m.Groups[2].Value.Trim();
            var summary = m.Groups[5].Value.Trim();
            embeds.Add(new RichEmbedDto(
                RichEmbedKind.SkillBundle, m.Groups[4].Value.Trim(),
                summary.Length > 0 ? summary : "Verified .intochatskill workflow",
                m.Groups[1].Value.Trim(), sha.Length > 0 ? sha : null,
                LanguageOrMime: "application/vnd.intochat.skill+json", SizeBytes: size > 0 ? size : null));
        }
        return SkillBundleTag().Replace(text, string.Empty).Trim();
    }

    private static string ExtractPollTagEmbeds(string text, List<RichEmbedDto> embeds)
    {
        foreach (Match m in PollTag().Matches(text))
        {
            var optionsRaw = m.Groups[2].Value.Trim();
            embeds.Add(new RichEmbedDto(RichEmbedKind.Poll, m.Groups[1].Value.Trim(), optionsRaw.Replace(';', '·'), PayloadJson: optionsRaw));
        }
        return PollTag().Replace(text, string.Empty).Trim();
    }

    private static string ExtractCiRunTagEmbeds(string text, List<RichEmbedDto> embeds)
    {
        foreach (Match m in CiRunTag().Matches(text))
        {
            embeds.Add(new RichEmbedDto(RichEmbedKind.CiRun, m.Groups[2].Value.Trim(), m.Groups[3].Value.Trim(), m.Groups[1].Value.Trim()));
        }
        return CiRunTag().Replace(text, string.Empty).Trim();
    }

    private static void AppendAttachmentEmbeds(AttachmentRef[]? attachments, List<RichEmbedDto> embeds)
    {
        if (attachments is not { Length: > 0 }) { return; }
        foreach (var att in attachments)
        {
            if (!string.IsNullOrWhiteSpace(att.Sha256) && att.FileName.EndsWith(".intochatskill", StringComparison.OrdinalIgnoreCase))
            {
                embeds.Add(new RichEmbedDto(RichEmbedKind.SkillBundle, att.FileName, "Attached .intochatskill bundle",
                    att.Id, att.Sha256, LanguageOrMime: att.MediaType, SizeBytes: att.SizeBytes));
            }
        }
    }

    private static string? ResolveRoot(Dictionary<string, string?> parentById, string? replyTo)
    {
        if (string.IsNullOrWhiteSpace(replyTo)) { return null; }
        var current = replyTo.Trim();
        var hops = 0;
        while (hops++ < 32 && parentById.TryGetValue(current, out var parent) && !string.IsNullOrWhiteSpace(parent))
        {
            current = parent.Trim();
        }
        return current;
    }
}
