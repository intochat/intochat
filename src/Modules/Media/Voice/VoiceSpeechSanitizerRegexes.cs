using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Voice;

internal static partial class VoiceSpeechSanitizerRegexes
{
    [GeneratedRegex(@"```[\s\S]*?```", RegexOptions.Compiled)]
    public static partial Regex FencedCodeBlockRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\((?:https?|os)://[^\)]+\)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex MarkdownLinkRegex();

    [GeneratedRegex(@"(?:https?|os)://\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex BareUrlRegex();

    [GeneratedRegex(@"^(\s*[-*_]\s*){3,}$", RegexOptions.Compiled)]
    public static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^(?:#{1,6}\s+|>\s*|[-*+]\s+|\d+[.)]\s+)+", RegexOptions.Compiled)]
    public static partial Regex LinePrefixRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.Compiled)]
    public static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"(?:\*\*|__|\*|_)([^\*_]+?)(?:\*\*|__|\*|_)", RegexOptions.Compiled)]
    public static partial Regex BoldItalicRegex();

    [GeneratedRegex(@"~~([^~]+)~~", RegexOptions.Compiled)]
    public static partial Regex StrikethroughRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    public static partial Regex MultiWhitespaceRegex();
}
