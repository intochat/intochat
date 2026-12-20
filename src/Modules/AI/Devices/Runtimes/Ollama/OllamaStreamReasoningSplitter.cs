using System.Text;

namespace IntoChat.OS.Modules.AI.Devices.Runtimes.Ollama;

internal sealed class OllamaStreamReasoningSplitter
{
    private const string OpenTag = "<think>";
    private const string CloseTag = "</think>";
    private const int ImplicitThinkLookaheadChars = 1_600;

    private readonly StringBuilder _buf = new();
    private bool _decidedStart;
    private bool _inThink;

    public (string Reasoning, string Visible) Push(string chunk)
    {
        _buf.Append(chunk);
        var reasoning = new StringBuilder();
        var visible = new StringBuilder();

        while (_buf.Length > 0)
        {
            var current = _buf.ToString();
            if (!_decidedStart)
            {
                if (!TryDecideStart(current, reasoning)) { break; }
                continue;
            }

            if (_inThink)
            {
                if (!ConsumeInThink(current, reasoning)) { break; }
            }
            else if (!ConsumeVisible(current, reasoning, visible))
            {
                break;
            }
        }

        return (reasoning.ToString(), visible.ToString());
    }

    public (string Reasoning, string Visible) Flush()
    {
        if (_buf.Length == 0) { return (string.Empty, string.Empty); }
        var rest = _buf.ToString();
        _buf.Clear();
        var closeIdx = rest.IndexOf(CloseTag, StringComparison.OrdinalIgnoreCase);
        if (closeIdx >= 0)
        {
            _inThink = false;
            return (rest[..closeIdx], rest[(closeIdx + CloseTag.Length)..].TrimStart('\r', '\n'));
        }

        return _inThink ? (rest, string.Empty) : (string.Empty, rest);
    }

    private bool TryDecideStart(string current, StringBuilder reasoning)
    {
        var trimmed = current.TrimStart();
        if (trimmed.Length == 0 || (OpenTag.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) && trimmed.Length < OpenTag.Length))
        {
            return false;
        }

        if (trimmed.StartsWith(OpenTag, StringComparison.OrdinalIgnoreCase))
        {
            var openIdx = current.IndexOf(OpenTag, StringComparison.OrdinalIgnoreCase);
            _buf.Remove(0, openIdx + OpenTag.Length);
            _decidedStart = true;
            _inThink = true;
            return true;
        }

        var orphanClose = current.IndexOf(CloseTag, StringComparison.OrdinalIgnoreCase);
        if (orphanClose >= 0)
        {
            reasoning.Append(current, 0, orphanClose);
            _buf.Remove(0, orphanClose + CloseTag.Length);
            TrimLeadingNewlines(_buf);
            _decidedStart = true;
            _inThink = false;
            return true;
        }

        if (LooksLikeImplicitThinkPreamble(trimmed) && current.Length < ImplicitThinkLookaheadChars)
        {
            return false;
        }

        _decidedStart = true;
        _inThink = false;
        return true;
    }

    private bool ConsumeInThink(string current, StringBuilder reasoning)
    {
        var closeIdx = current.IndexOf(CloseTag, StringComparison.OrdinalIgnoreCase);
        if (closeIdx >= 0)
        {
            reasoning.Append(current, 0, closeIdx);
            _buf.Remove(0, closeIdx + CloseTag.Length);
            TrimLeadingNewlines(_buf);
            _inThink = false;
            return true;
        }

        var safeLen = SafePrefixLength(current, CloseTag);
        if (safeLen == 0) { return false; }
        reasoning.Append(current, 0, safeLen);
        _buf.Remove(0, safeLen);
        return true;
    }

    private bool ConsumeVisible(string current, StringBuilder reasoning, StringBuilder visible)
    {
        var nextOpen = current.IndexOf(OpenTag, StringComparison.OrdinalIgnoreCase);
        if (nextOpen >= 0)
        {
            visible.Append(current, 0, nextOpen);
            _buf.Remove(0, nextOpen + OpenTag.Length);
            _inThink = true;
            return true;
        }

        var orphanClose = current.IndexOf(CloseTag, StringComparison.OrdinalIgnoreCase);
        if (orphanClose >= 0)
        {
            reasoning.Append(current, 0, orphanClose);
            _buf.Remove(0, orphanClose + CloseTag.Length);
            TrimLeadingNewlines(_buf);
            return true;
        }

        var safeLen = Math.Min(SafePrefixLength(current, OpenTag), SafePrefixLength(current, CloseTag));
        if (safeLen == 0) { return false; }
        visible.Append(current, 0, safeLen);
        _buf.Remove(0, safeLen);
        return true;
    }

    private static bool LooksLikeImplicitThinkPreamble(string trimmed)
        => trimmed.StartsWith("样例的思考过程", StringComparison.Ordinal)
            || trimmed.StartsWith("思考过程", StringComparison.Ordinal)
            || trimmed.StartsWith("Okay, the user", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Okay, let's", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Let me think", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("First, I need to", StringComparison.OrdinalIgnoreCase);

    private static int SafePrefixLength(string text, string tag)
    {
        var maxCheck = Math.Min(text.Length, tag.Length - 1);
        for (var suffixLen = maxCheck; suffixLen >= 1; suffixLen--)
        {
            if (tag.StartsWith(text[^suffixLen..], StringComparison.OrdinalIgnoreCase))
            {
                return text.Length - suffixLen;
            }
        }

        return text.Length;
    }

    private static void TrimLeadingNewlines(StringBuilder sb)
    {
        while (sb.Length > 0 && sb[0] is '\r' or '\n') { sb.Remove(0, 1); }
    }
}
