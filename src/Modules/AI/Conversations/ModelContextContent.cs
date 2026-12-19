using System.Globalization;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

internal static class ModelContextContent
{
    public const int MaxInlineTextAttachmentBytes = 64 * 1024;
    public const int MaxInlineBinaryAttachmentBytes = 8 * 1024 * 1024;

    public static AiContent[] ProjectSaidContent(Said said, Func<AttachmentRef, AiContent?>? resolveAttachment = null)
    {
        ArgumentNullException.ThrowIfNull(said);
        if (said.Attachments is not { Length: > 0 })
        {
            return [new AiText(said.Text)];
        }

        var parts = new List<AiContent>(said.Attachments.Length + 1);
        var textBuilder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(said.Text))
        {
            textBuilder.Append(said.Text);
        }

        foreach (var attachment in said.Attachments)
        {
            AppendAttachmentPart(attachment, resolveAttachment, textBuilder, parts);
        }

        parts.Insert(0, new AiText(textBuilder.ToString()));
        return [.. parts];
    }

    public static async ValueTask<Func<AttachmentRef, AiContent?>> CreateStoreResolverAsync(
        BrainId brain,
        IEnumerable<Said> saidEntries,
        FileAttachmentStore? store,
        bool modelSupportsVision,
        CancellationToken ct)
    {
        if (store is null)
        {
            return static _ => null;
        }

        var map = new Dictionary<string, AiContent>(StringComparer.Ordinal);
        foreach (var att in saidEntries.Where(static s => !s.Deleted && s.Attachments is { Length: > 0 }).SelectMany(static s => s.Attachments!))
        {
            if (string.Equals(att.Kind, AttachmentValidator.KindVoiceNote, StringComparison.Ordinal) || map.ContainsKey(att.Id))
            {
                continue;
            }

            if (await store.TryReadAsync(brain, att.Id, ct).ConfigureAwait(false) is { Bytes.Length: > 0 } stored
                && ResolveStoredContent(stored, modelSupportsVision) is { } content)
            {
                map[att.Id] = content;
            }
        }

        return att => map.GetValueOrDefault(att.Id);
    }

    private static void AppendAttachmentPart(AttachmentRef attachment, Func<AttachmentRef, AiContent?>? resolveAttachment, StringBuilder textBuilder, List<AiContent> parts)
    {
        if (textBuilder.Length > 0)
        {
            textBuilder.AppendLine();
        }

        if (string.Equals(attachment.Kind, AttachmentValidator.KindVoiceNote, StringComparison.Ordinal))
        {
            AppendVoiceNoteText(attachment, textBuilder);
            return;
        }

        var resolved = resolveAttachment?.Invoke(attachment);
        if (resolved is AiText inlineText)
        {
            textBuilder.Append(inlineText.Text);
            return;
        }

        var prefix = string.Equals(attachment.Kind, AttachmentValidator.KindImage, StringComparison.Ordinal) ? "[Attached image: " : "[Attached file: ";
        textBuilder.Append(prefix).Append(attachment.FileName).Append(" (").Append(attachment.MediaType).Append(", ")
            .Append(attachment.SizeBytes.ToString(CultureInfo.InvariantCulture)).Append(" bytes)]");
        if (resolved is not null)
        {
            parts.Add(resolved);
        }
    }

    private static void AppendVoiceNoteText(AttachmentRef attachment, StringBuilder textBuilder)
    {
        var duration = FormatDuration(attachment.DurationMs);
        if (!string.IsNullOrWhiteSpace(attachment.Transcript))
        {
            textBuilder.Append("[Voice note (").Append(duration).Append(", ").Append(attachment.FileName).Append(")]: ").Append(attachment.Transcript);
            return;
        }

        textBuilder.Append("[Voice note (").Append(duration).Append(", ").Append(attachment.FileName).Append(", ").Append(attachment.MediaType).Append(")]");
    }

    private static AiContent? ResolveStoredContent(StoredAttachment stored, bool modelSupportsVision)
    {
        if (string.Equals(stored.Metadata.Kind, AttachmentValidator.KindImage, StringComparison.Ordinal))
        {
            return modelSupportsVision && stored.Bytes.Length <= MaxInlineBinaryAttachmentBytes ? new AiBinary(stored.Bytes, stored.Metadata.MediaType) : null;
        }

        if (AttachmentValidator.IsInlineUtf8MediaType(stored.Metadata.MediaType))
        {
            var body = stored.Bytes.Length <= MaxInlineTextAttachmentBytes
                ? Encoding.UTF8.GetString(stored.Bytes)
                : Encoding.UTF8.GetString(stored.Bytes.AsSpan(0, MaxInlineTextAttachmentBytes)) + "\n... [truncated]";
            return new AiText($"<attached_file name=\"{stored.Metadata.FileName}\" media_type=\"{stored.Metadata.MediaType}\">\n{body}\n</attached_file>");
        }

        return string.Equals(stored.Metadata.MediaType, "application/pdf", StringComparison.OrdinalIgnoreCase)
            && modelSupportsVision
            && stored.Bytes.Length <= MaxInlineBinaryAttachmentBytes
            ? new AiBinary(stored.Bytes, "application/pdf")
            : null;
    }

    private static string FormatDuration(int? durationMs)
    {
        if (durationMs is not > 0)
        {
            return "0:00";
        }

        var totalSeconds = (int)Math.Round(durationMs.Value / 1000.0);
        return string.Create(CultureInfo.InvariantCulture, $"{totalSeconds / 60}:{totalSeconds % 60:D2}");
    }
}
