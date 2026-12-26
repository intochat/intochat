using System.Text;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal static class SentenceChunker
{
    private const int MinFirstClauseChars = 36;

    public static IEnumerable<string> Complete(StringBuilder pending, bool allowFirstClauseSplit = false)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Length == 0) { return []; }

        var text = pending.ToString();
        var results = new List<string>();
        var start = 0;
        var i = 0;
        var emittedAny = false;

        while (i < text.Length)
        {
            if (TryConsumeBreak(text, ref i, ref start, allowFirstClauseSplit, ref emittedAny, results))
            {
                continue;
            }

            i++;
        }

        if (start > 0) { pending.Remove(0, start); }
        return results;
    }

    private static bool TryConsumeBreak(
        string text, ref int i, ref int start, bool allowFirstClauseSplit, ref bool emittedAny, List<string> results)
    {
        var c = text[i];
        if (c == '\n') { EmitSpan(text, start, i, i + 1, ref i, ref start, ref emittedAny, results); return true; }

        if (c is '.' or '!' or '?')
        {
            if (c == '.' && i > 0 && i + 1 < text.Length && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]))
            {
                i++;
                return true;
            }

            var end = i + 1;
            while (end < text.Length && text[end] is '.' or '!' or '?' or '"' or '\'' or ')' or ']') { end++; }
            EmitSpan(text, start, end, end, ref i, ref start, ref emittedAny, results);
            return true;
        }

        if (allowFirstClauseSplit && !emittedAny && (i - start) >= MinFirstClauseChars
            && c is ',' or ';' or ':' or '—' && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]))
        {
            EmitSpan(text, start, i + 1, i + 1, ref i, ref start, ref emittedAny, results);
            return true;
        }

        return false;
    }

    private static void EmitSpan(
        string text, int sliceStart, int sliceEnd, int scanFrom, ref int i, ref int start, ref bool emittedAny, List<string> results)
    {
        var piece = text[sliceStart..sliceEnd].Trim();
        if (piece.Length > 0) { results.Add(piece); emittedAny = true; }
        i = scanFrom;
        while (i < text.Length && char.IsWhiteSpace(text[i])) { i++; }
        start = i;
    }
}
