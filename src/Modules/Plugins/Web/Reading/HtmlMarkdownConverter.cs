using System.Net;
using System.Text;

namespace IntoChat.OS.Modules.Web.Reading;

internal sealed partial class HtmlMarkdownConverter(string html, Uri baseUrl)
{
    private static readonly HashSet<string> RawDropTags = new(StringComparer.OrdinalIgnoreCase) { "script", "style" };
    private static readonly HashSet<string> DropTags = new(StringComparer.OrdinalIgnoreCase) { "nav", "footer", "header", "aside", "form", "svg", "noscript", "template" };
    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase) { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr" };

    private readonly StringBuilder _output = new(Math.Min(html.Length, 4096));
    private readonly StringBuilder _title = new();
    private readonly Stack<string> _skipStack = new();
    private readonly Stack<ListFrame> _lists = new();

    private bool _inTitle;
    private bool _inPre;
    private bool _inBlockquote;
    private StringBuilder? _h1Capture;
    private string? _firstH1;
    private bool _inLink;
    private string? _linkHref;
    private StringBuilder? _linkText;
    private bool _inTable;
    private List<List<string>>? _tableRows;
    private List<string>? _currentRow;
    private StringBuilder? _cellText;

    public (string Title, string Markdown) Run()
    {
        ScanHtml();
        FlushTable();
        FlushLink();
        var title = HtmlTextExtractor.CollapseWhitespace(WebUtility.HtmlDecode(_title.ToString()));
        if (string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(_firstH1)) { title = _firstH1; }
        return (title, NormalizeMarkdown(_output.ToString()));
    }

    private void ScanHtml()
    {
        var i = 0;
        var len = html.Length;
        while (i < len)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0) { EmitText(html.AsSpan(i)); break; }
            if (lt > i) { EmitText(html.AsSpan(i, lt - i)); }
            if (TrySkipCommentOrInstruction(lt, len, out var next)) { i = next; continue; }
            var tagEnd = HtmlTextExtractor.FindTagEnd(html, lt + 1);
            if (tagEnd < 0) { EmitText(html.AsSpan(lt)); break; }
            i = HandleTag(lt + 1, tagEnd);
        }
    }

    private bool TrySkipCommentOrInstruction(int lt, int len, out int next)
    {
        if (lt + 3 < len && html[lt + 1] == '!' && html[lt + 2] == '-' && html[lt + 3] == '-')
        {
            var endComment = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
            next = endComment < 0 ? len : endComment + 3;
            return true;
        }
        if (lt + 1 < len && (html[lt + 1] == '!' || html[lt + 1] == '?'))
        {
            var gt = html.IndexOf('>', lt + 2);
            next = gt < 0 ? len : gt + 1;
            return true;
        }
        next = 0;
        return false;
    }

    private int HandleTag(int start, int end)
    {
        if (!TryParseTagHeader(html.AsSpan(start, end - start), out var tag, out var closing, out var selfClosing, out var attrs))
        {
            return end + 1;
        }
        if (!closing && RawDropTags.Contains(tag)) { return SkipRawElement(tag, selfClosing, end); }
        if (_skipStack.Count > 0) { UpdateSkipStack(tag, closing, selfClosing); return end + 1; }
        if (!closing && DropTags.Contains(tag)) { if (!selfClosing) { _skipStack.Push(tag); } return end + 1; }
        if (tag == "title") { _inTitle = !closing; return end + 1; }
        if (_inTitle) { return end + 1; }
        DispatchTag(tag, closing, selfClosing, attrs);
        return end + 1;
    }

    private static bool TryParseTagHeader(ReadOnlySpan<char> span, out string tag, out bool closing, out bool selfClosing, out ReadOnlySpan<char> attrs)
    {
        span = span.Trim();
        tag = string.Empty;
        closing = false;
        selfClosing = false;
        attrs = ReadOnlySpan<char>.Empty;
        if (span.IsEmpty) { return false; }
        closing = span[0] == '/';
        if (closing) { span = span[1..].TrimStart(); }
        selfClosing = !closing && span.EndsWith('/');
        if (selfClosing) { span = span[..^1].TrimEnd(); }
        var nameEnd = 0;
        while (nameEnd < span.Length && !char.IsWhiteSpace(span[nameEnd]) && span[nameEnd] != '/') { nameEnd++; }
        if (nameEnd == 0) { return false; }
        tag = span[..nameEnd].ToString().ToLowerInvariant();
        attrs = nameEnd < span.Length ? span[nameEnd..] : ReadOnlySpan<char>.Empty;
        return true;
    }

    private int SkipRawElement(string tag, bool selfClosing, int end)
    {
        if (selfClosing) { return end + 1; }
        var closeMarker = "</" + tag;
        var closeStart = html.IndexOf(closeMarker, end + 1, StringComparison.OrdinalIgnoreCase);
        if (closeStart < 0) { return html.Length; }
        var closeEnd = html.IndexOf('>', closeStart + closeMarker.Length);
        return closeEnd < 0 ? html.Length : closeEnd + 1;
    }

    private void UpdateSkipStack(string tag, bool closing, bool selfClosing)
    {
        if (closing && _skipStack.Contains(tag))
        {
            while (_skipStack.Count > 0 && !string.Equals(_skipStack.Pop(), tag, StringComparison.Ordinal)) { }
        }
        else if (!closing && !selfClosing && !VoidTags.Contains(tag) && DropTags.Contains(tag))
        {
            _skipStack.Push(tag);
        }
    }

    private void DispatchTag(string tag, bool closing, bool selfClosing, ReadOnlySpan<char> attrs)
    {
        switch (tag)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6": HandleHeading(tag, closing); break;
            case "p" or "div" or "section" or "article" or "main": EnsureBlockBreak(); break;
            case "blockquote": HandleBlockquote(closing); break;
            case "br": HandleLineBreak(closing); break;
            case "hr": if (!closing) { EnsureBlockBreak(); ActiveTarget().Append("---"); EnsureBlockBreak(); } break;
            case "ul" or "ol": HandleListContainer(tag, closing); break;
            case "li": HandleListItem(closing); break;
            case "a": HandleAnchor(closing, selfClosing, attrs); break;
            case "pre": HandlePre(closing); break;
            case "code": if (!_inPre) { ActiveTarget().Append('`'); } break;
            case "strong" or "b": if (!_inPre) { ActiveTarget().Append("**"); } break;
            case "em" or "i": if (!_inPre) { ActiveTarget().Append('*'); } break;
            case "table": HandleTable(closing); break;
            case "tr": HandleTableRow(closing); break;
            case "th" or "td": HandleTableCell(closing); break;
        }
    }

    private sealed class ListFrame(bool ordered)
    {
        public bool Ordered { get; } = ordered;
        public int Index { get; set; }
    }
}
