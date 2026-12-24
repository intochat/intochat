using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Orleans;

namespace IntoChat.Chat.Contracts;

[GenerateSerializer, Alias("chat.contracts.thread-ref")]
public readonly record struct ThreadRef([property: Id(0)] BrainId Host, [property: Id(1)] string Key)
{
    public const string KeyPrefix = ChatDefaults.ThreadKeyPrefix;

    public static ThreadRef From(NeuronId id) => new(id.Brain, id.Key);

    public static ThreadRef Local(BrainId host, string threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        var clean = threadId.Trim();
        return new(host, clean.StartsWith(KeyPrefix, StringComparison.Ordinal) ? clean : KeyPrefix + clean);
    }

    public static bool TryParse(string? wire, out ThreadRef value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(wire)) { return false; }
        var trimmed = wire.Trim();
        var bar = trimmed.IndexOf('|');
        if (bar > 0)
        {
            var host = trimmed[..bar];
            var key = trimmed[(bar + 1)..];
            if (!BrainId.IsValid(host) || string.IsNullOrWhiteSpace(key)) { return false; }
            value = new ThreadRef(new BrainId(host), key);
            return true;
        }
        if (NeuronId.TryParse(trimmed, out var id)) { value = From(id); return true; }
        return false;
    }

    public string ShortKey => Key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? Key[KeyPrefix.Length..] : Key;

    public NeuronId ToNeuronId() => new(Host, ChatDefaults.ThreadNeuronType, Key);

    public string ToWire() => $"{Host.Value}|{Key}";
}

public static partial class Threads
{
    public const string Type = ChatDefaults.ShelfNeuronType;
    public const int MaxListed = 500;
    public const int MaxPage = 100;
    public const int TitleClip = 52;
    public const int TitleMax = 120;
    public const int FolderMax = 64;
    public const int ModelChoiceMax = 512;
    public const int PreviewClip = 80;
    public const string NewChat = "New chat";
    public const string Untitled = "Untitled";

    [GeneratedRegex("^(main|c-[0-9a-f]{8}|c-[0-9a-f]{32})$", RegexOptions.CultureInvariant)]
    private static partial Regex LocalIdPattern();

    public static bool IsLocalId(string? id) => id is not null && LocalIdPattern().IsMatch(id);

    public static bool IsValidId(string? id)
        => !string.IsNullOrWhiteSpace(id) && id.Length <= 256 && !id.Any(char.IsControl);

    public static string EntryIdFor(BrainId ownerBrain, NeuronId thread)
        => thread.Brain == ownerBrain
            ? (thread.Key.StartsWith(ChatDefaults.ThreadKeyPrefix, StringComparison.Ordinal)
                ? thread.Key[ChatDefaults.ThreadKeyPrefix.Length..]
                : thread.Key)
            : thread.FullKey();

    public static string? PreviewFrom(string? message) => CleanText(message, PreviewClip);

    public static string TitleFrom(string? message) => CleanText(message, TitleClip) ?? NewChat;

    public static string ValidTitle(string? title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > TitleMax || HasForbiddenChars(trimmed))
        {
            throw new ArgumentException($"A thread title is one line of 1 to {TitleMax} visible characters.", nameof(title));
        }
        return trimmed;
    }

    public static string? ValidFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) { return null; }
        var trimmed = folder.Trim();
        if (trimmed.Length > FolderMax || HasForbiddenChars(trimmed))
        {
            throw new ArgumentException($"A folder name is one line of 1 to {FolderMax} visible characters.", nameof(folder));
        }
        return trimmed;
    }

    private static string? CleanText(string? message, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(message)) { return null; }
        var text = new StringBuilder(Math.Min(message.Length, maxLen * 4));
        var space = false;
        for (var at = 0; at < message.Length && text.Length <= maxLen * 4; at++)
        {
            var c = message[at];
            if (char.IsWhiteSpace(c)) { space = text.Length > 0; continue; }
            if (char.IsControl(c) || (Invisible(c) && !Joins(message, at))) { continue; }
            if (space) { text.Append(' '); space = false; }
            text.Append(c);
        }
        var line = Clip(text.ToString(), maxLen).TrimEnd();
        return line.Length == 0 ? null : line;
    }

    private static bool HasForbiddenChars(string text)
        => text.Any(char.IsControl) || Enumerable.Range(0, text.Length).Any(at => Invisible(text[at]) && !Joins(text, at));

    private static bool Invisible(char c) => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
    private static bool Joins(string text, int at) => text[at] == '\u200D' && at > 0 && at < text.Length - 1 && Visible(text[at - 1]) && Visible(text[at + 1]);
    private static bool Visible(char c) => !char.IsWhiteSpace(c) && !char.IsControl(c) && !Invisible(c);

    private static string Clip(string text, int limit)
    {
        if (text.Length <= limit) { return text; }
        var length = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            if (length + element.Length > limit) { break; }
            length += element.Length;
        }
        return text[..length];
    }
}
