using System.Net;
using System.Text;

namespace IntoChat.OS.Modules.Web.Reading;

internal sealed partial class HtmlMarkdownConverter
{
    private void HandleHeading(string tag, bool closing)
    {
        if (!closing)
        {
            EnsureBlockBreak();
            var level = tag[1] - '0';
            ActiveTarget().Append('#', level).Append(' ');
            if (level == 1 && _firstH1 is null) { _h1Capture = new StringBuilder(); }
            return;
        }
        if (tag == "h1" && _h1Capture is not null)
        {
            _firstH1 = HtmlTextExtractor.CollapseWhitespace(_h1Capture.ToString());
            _h1Capture = null;
        }
        EnsureBlockBreak();
    }

    private void HandleBlockquote(bool closing)
    {
        if (!closing) { EnsureBlockBreak(); _inBlockquote = true; ActiveTarget().Append("> "); return; }
        _inBlockquote = false;
        EnsureBlockBreak();
    }

    private void HandleLineBreak(bool closing)
    {
        if (closing) { return; }
        ActiveTarget().Append('\n');
        if (_inBlockquote) { ActiveTarget().Append("> "); }
    }

    private void HandleListContainer(string tag, bool closing)
    {
        if (!closing)
        {
            if (_lists.Count == 0) { EnsureBlockBreak(); } else { EnsureLineBreak(); }
            _lists.Push(new ListFrame(tag == "ol"));
            return;
        }
        if (_lists.Count > 0) { _lists.Pop(); }
        if (_lists.Count == 0) { EnsureBlockBreak(); } else { EnsureLineBreak(); }
    }

    private void HandleListItem(bool closing)
    {
        if (closing) { EnsureLineBreak(); return; }
        EnsureLineBreak();
        var indent = Math.Max(0, _lists.Count - 1) * 2;
        var target = ActiveTarget();
        if (indent > 0) { target.Append(' ', indent); }
        if (_lists.TryPeek(out var frame) && frame.Ordered) { frame.Index++; target.Append(frame.Index).Append(". "); }
        else { target.Append("- "); }
    }

    private void HandleAnchor(bool closing, bool selfClosing, ReadOnlySpan<char> attrs)
    {
        if (!closing && !selfClosing)
        {
            FlushLink();
            _inLink = true;
            _linkHref = ResolveLink(HtmlTextExtractor.ExtractAttribute(attrs, "href"));
            _linkText = new StringBuilder();
        }
        else if (closing) { FlushLink(); }
    }

    private void HandlePre(bool closing)
    {
        if (!closing) { EnsureBlockBreak(); _inPre = true; ActiveTarget().Append("```\n"); return; }
        if (!_inPre) { return; }
        var target = ActiveTarget();
        if (target.Length > 0 && target[^1] != '\n') { target.Append('\n'); }
        target.Append("```");
        _inPre = false;
        EnsureBlockBreak();
    }

    private void HandleTable(bool closing)
    {
        if (!closing) { FlushTable(); EnsureBlockBreak(); _inTable = true; _tableRows = []; return; }
        FlushTable();
    }

    private void HandleTableRow(bool closing)
    {
        if (!_inTable) { return; }
        FlushCell();
        if (!closing) { _currentRow = []; return; }
        if (_currentRow is { Count: > 0 }) { _tableRows!.Add(_currentRow); }
        _currentRow = null;
    }

    private void HandleTableCell(bool closing)
    {
        if (!_inTable) { return; }
        FlushCell();
        if (!closing) { _currentRow ??= []; _cellText = new StringBuilder(); }
    }

    private void EmitText(ReadOnlySpan<char> raw)
    {
        if (raw.IsEmpty || _skipStack.Count > 0) { return; }
        if (_inTitle) { _title.Append(raw); return; }
        var decoded = WebUtility.HtmlDecode(raw.ToString());
        if (_inPre) { ActiveTarget().Append(decoded.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')); return; }
        var collapsed = HtmlTextExtractor.CollapseRuns(decoded);
        if (collapsed.Length == 0) { return; }
        AppendCollapsedText(collapsed);
    }

    private void AppendCollapsedText(string collapsed)
    {
        var target = ActiveTarget();
        if (collapsed == " ")
        {
            if (target.Length == 0 || target[^1] is '\n' or ' ' or '(' or '[' or '`') { return; }
            target.Append(' ');
            _h1Capture?.Append(' ');
            return;
        }
        if (collapsed[0] == ' ' && (target.Length == 0 || target[^1] is '\n' or ' ')) { collapsed = collapsed[1..]; }
        target.Append(collapsed);
        _h1Capture?.Append(collapsed);
    }

    private StringBuilder ActiveTarget() => _inLink && _linkText is not null ? _linkText : _cellText ?? _output;

    private void FlushLink()
    {
        if (!_inLink) { return; }
        var text = HtmlTextExtractor.CollapseWhitespace(_linkText?.ToString() ?? string.Empty);
        var href = _linkHref;
        _inLink = false; _linkHref = null; _linkText = null;
        if (text.Length == 0) { return; }
        var target = ActiveTarget();
        if (href is not null) { target.Append('[').Append(text).Append("](").Append(href).Append(')'); } else { target.Append(text); }
        _h1Capture?.Append(text);
    }

    private void FlushCell()
    {
        if (_cellText is null) { return; }
        FlushLink();
        _currentRow?.Add(HtmlTextExtractor.CollapseWhitespace(_cellText.ToString()).Replace("|", "\\|", StringComparison.Ordinal));
        _cellText = null;
    }

    private void FlushTable()
    {
        if (!_inTable) { return; }
        FlushCell();
        if (_currentRow is { Count: > 0 }) { _tableRows?.Add(_currentRow); }
        var rows = _tableRows;
        _inTable = false; _tableRows = null; _currentRow = null; _cellText = null;
        if (rows is not { Count: > 0 }) { return; }
        var cols = rows.Max(static r => r.Count);
        if (cols == 0) { return; }
        WriteMarkdownTable(rows, cols);
    }

    private void WriteMarkdownTable(List<List<string>> rows, int cols)
    {
        EnsureBlockBreak();
        AppendTableRow(rows[0], cols);
        _output.Append('|');
        for (var c = 0; c < cols; c++) { _output.Append(" --- |"); }
        _output.Append('\n');
        for (var r = 1; r < rows.Count; r++) { AppendTableRow(rows[r], cols); }
        EnsureBlockBreak();
    }

    private void AppendTableRow(List<string> row, int cols)
    {
        _output.Append('|');
        for (var c = 0; c < cols; c++) { _output.Append(' ').Append(c < row.Count ? row[c] : string.Empty).Append(" |"); }
        _output.Append('\n');
    }

    private void EnsureBlockBreak()
    {
        if (_cellText is not null || _inLink) { return; }
        TrimTrailingSpaces(_output);
        if (_output.Length == 0) { return; }
        if (_output[^1] != '\n') { _output.Append("\n\n"); }
        else if (_output.Length >= 2 && _output[^2] != '\n') { _output.Append('\n'); }
    }

    private void EnsureLineBreak()
    {
        if (_cellText is not null || _inLink) { return; }
        TrimTrailingSpaces(_output);
        if (_output.Length > 0 && _output[^1] != '\n') { _output.Append('\n'); }
    }

    private string? ResolveLink(string? rawHref)
    {
        if (string.IsNullOrWhiteSpace(rawHref)) { return null; }
        var decoded = WebUtility.HtmlDecode(rawHref.Trim());
        if (decoded.StartsWith('#')) { return null; }
        return Uri.TryCreate(baseUrl, decoded, out var resolved) && resolved.IsAbsoluteUri && resolved.Scheme is "http" or "https" ? resolved.AbsoluteUri : null;
    }

    private static void TrimTrailingSpaces(StringBuilder sb) { while (sb.Length > 0 && sb[^1] == ' ') { sb.Length--; } }

    private static string NormalizeMarkdown(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var blankRun = 0;
        var inFence = false;
        foreach (var line in raw.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = inFence ? line : line.TrimEnd();
            if (trimmed.StartsWith("```", StringComparison.Ordinal)) { inFence = !inFence; }
            if (!inFence && trimmed.Length == 0) { if (sb.Length > 0 && blankRun < 1) { sb.Append('\n'); blankRun++; } continue; }
            blankRun = 0;
            if (sb.Length > 0) { sb.Append('\n'); }
            sb.Append(trimmed);
        }
        return sb.ToString().Trim();
    }
}
