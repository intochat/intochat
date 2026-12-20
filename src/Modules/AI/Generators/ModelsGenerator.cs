using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace IntoChat.OS.Modules.AI.Generators;

[Generator(LanguageNames.CSharp)]
public sealed class ModelsGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor InvalidCatalog = new(
        "ICAI001", "Invalid models.json catalog", "{0}", "IntoChat.AI", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(static file => string.Equals(Path.GetFileName(file.Path), "models.json", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, cancellationToken) => (file.Path, Text: file.GetText(cancellationToken)?.ToString()));
        context.RegisterSourceOutput(files, static (spc, item) => Execute(spc, item.Path, item.Text));
    }

    private static void Execute(SourceProductionContext context, string path, string? text)
    {
        if (text is null) { context.ReportDiagnostic(Diagnostic.Create(InvalidCatalog, Location.None, $"Could not read '{path}'.")); return; }
        if (!ModelCatalogJsonParser.TryParse(text, path, out var catalog, out var error))
        {
            context.ReportDiagnostic(Diagnostic.Create(InvalidCatalog, Location.None, error!));
            return;
        }
        context.AddSource("Models.g.cs", SourceText.From(KnownModelsEmitter.Emit(catalog), Encoding.UTF8));
    }
}

internal sealed class PriceEntry(decimal input, decimal output, decimal? cached, decimal? reasoning)
{
    public readonly decimal Input = input, Output = output;
    public readonly decimal? Cached = cached, Reasoning = reasoning;
}

internal sealed class ModelEntry(
    string id, string member, string provider, string family, string name, string where,
    List<string> can, string tier, long? bytes, int? contextWindowTokens, List<string> aliases, PriceEntry? price)
{
    public readonly string Id = id, Member = member, Provider = provider, Family = family, Name = name, Where = where, Tier = tier;
    public readonly List<string> Can = can, Aliases = aliases;
    public readonly long? Bytes = bytes;
    public readonly int? ContextWindowTokens = contextWindowTokens;
    public readonly PriceEntry? Price = price;
}

internal sealed class ModelCatalogData(
    List<ModelEntry> entries,
    List<KeyValuePair<string, string>> deviceDefaults,
    List<KeyValuePair<string, string>> cloudDefaults)
{
    public readonly List<ModelEntry> Entries = entries;
    public readonly List<KeyValuePair<string, string>> DeviceDefaults = deviceDefaults, CloudDefaults = cloudDefaults;

    public static bool IsValidIdentifier(string s)
    {
        if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) { return false; }
        for (var i = 1; i < s.Length; i++) { if (!(char.IsLetterOrDigit(s[i]) || s[i] == '_')) { return false; } }
        return true;
    }

    public static bool Register(ModelEntry e, HashSet<string> ids, HashSet<string> members, Dictionary<string, string> keys, out string? error)
    {
        if (!ids.Add(e.Id)) { error = $"Duplicate model id '{e.Id}'."; return false; }
        if (!members.Add(e.Member)) { error = $"Duplicate model member '{e.Member}'."; return false; }
        if (!Claim(e.Id, e.Id, e.Member, false, keys, out error)) { return false; }
        foreach (var alias in e.Aliases) { var t = alias.Trim(); if (t.Length > 0 && !Claim(e.Id, t, e.Member, true, keys, out error)) { return false; } }
        error = null;
        return true;
    }

    public static bool ValidateDefaults(List<KeyValuePair<string, string>> defaults, string section, HashSet<string> knownIds, out string? error)
    {
        foreach (var pair in defaults)
        {
            if (!knownIds.Contains(pair.Value)) { error = $"Role '{pair.Key}' in models.json {section} references unknown model id '{pair.Value}'."; return false; }
        }
        error = null;
        return true;
    }

    private static bool Claim(string id, string key, string member, bool isAlias, Dictionary<string, string> keys, out string? error)
    {
        if (keys.TryGetValue(key, out var existing) && existing != member)
        {
            error = isAlias ? $"Model '{id}' alias '{key}' conflicts with '{existing}'." : $"Model '{id}' conflicts on lookup key '{key}' with '{existing}'.";
            return false;
        }
        keys[key] = member;
        error = null;
        return true;
    }
}

internal struct JsonCursor(string text)
{
    private int _pos = 0;
    public bool HasMore() => SkipWs();
    public bool TryPeek(out char ch) { ch = SkipWs() ? text[_pos] : default; return _pos < text.Length; }

    public void Expect(char expected)
    {
        if (!SkipWs() || text[_pos] != expected) { throw new FormatException($"Expected '{expected}' at position {_pos}."); }
        _pos++;
    }

    public bool NextObjectMember(ref bool first, out string key)
    {
        key = string.Empty;
        if (!NextItem(ref first, '}')) { return false; }
        if (!TryReadString(out var parsed)) { throw new FormatException($"Expected property name at position {_pos}."); }
        key = parsed!;
        Expect(':');
        return true;
    }

    public bool NextItem(ref bool first, char close)
    {
        if (!SkipWs()) { throw new FormatException("Unexpected end of JSON container."); }
        if (text[_pos] == close) { _pos++; return false; }
        if (!first) { Expect(','); }
        first = false;
        return true;
    }

    public bool TryReadNull() { if (!TryPeek(out var ch) || ch != 'n') { return false; } ExpectLiteral("null"); return true; }

    public bool TryReadString(out string? value)
    {
        if (!TryPeek(out var ch) || ch != '"') { value = null; return false; }
        var start = ++_pos;
        while (_pos < text.Length)
        {
            var c = text[_pos];
            if (c == '"') { value = text.Substring(start, _pos - start); _pos++; return true; }
            if (c == '\\') { value = ReadEscapedString(start); return true; }
            if (c < ' ') { throw new FormatException($"Unescaped control character at position {_pos}."); }
            _pos++;
        }
        throw new FormatException("Unterminated JSON string.");
    }

    public bool TryReadNumber(out string raw)
    {
        if (!TryPeek(out var ch) || (ch != '-' && (ch < '0' || ch > '9'))) { raw = string.Empty; return false; }
        var start = _pos;
        if (text[_pos] == '-') { _pos++; }
        ReadDigits();
        if (_pos < text.Length && text[_pos] == '.') { _pos++; ReadDigits(); }
        if (_pos < text.Length && (text[_pos] == 'e' || text[_pos] == 'E'))
        {
            _pos++;
            if (_pos < text.Length && (text[_pos] == '+' || text[_pos] == '-')) { _pos++; }
            ReadDigits();
        }
        raw = text.Substring(start, _pos - start);
        return true;
    }

    public void SkipValue()
    {
        if (!TryPeek(out var ch)) { throw new FormatException("Unexpected end of JSON."); }
        switch (ch)
        {
            case '"': _ = TryReadString(out _); break;
            case 'n': ExpectLiteral("null"); break;
            case 't': ExpectLiteral("true"); break;
            case 'f': ExpectLiteral("false"); break;
            case '{': Expect('{'); var fo = true; while (NextObjectMember(ref fo, out _)) { SkipValue(); } break;
            case '[': Expect('['); var fa = true; while (NextItem(ref fa, ']')) { SkipValue(); } break;
            default: if (!TryReadNumber(out _)) { throw new FormatException($"Unexpected character '{ch}' at position {_pos}."); } break;
        }
    }

    private bool SkipWs() { while (_pos < text.Length && text[_pos] is ' ' or '\t' or '\r' or '\n') { _pos++; } return _pos < text.Length; }

    private void ReadDigits()
    {
        var start = _pos;
        while (_pos < text.Length && text[_pos] >= '0' && text[_pos] <= '9') { _pos++; }
        if (_pos == start) { throw new FormatException($"Invalid JSON number at position {_pos}."); }
    }

    private void ExpectLiteral(string literal)
    {
        if (_pos + literal.Length > text.Length || string.CompareOrdinal(text, _pos, literal, 0, literal.Length) != 0)
        {
            throw new FormatException($"Invalid JSON literal at position {_pos}.");
        }
        _pos += literal.Length;
    }

    private string ReadEscapedString(int start)
    {
        var sb = new StringBuilder();
        _ = sb.Append(text, start, _pos - start);
        while (_pos < text.Length)
        {
            var ch = text[_pos++];
            if (ch == '"') { return sb.ToString(); }
            if (ch < ' ') { throw new FormatException($"Unescaped control character at position {_pos - 1}."); }
            _ = ch == '\\' ? sb.Append(ReadEscape()) : sb.Append(ch);
        }
        throw new FormatException("Unterminated JSON string.");
    }

    private char ReadEscape()
    {
        if (_pos >= text.Length) { throw new FormatException("Unterminated JSON escape."); }
        return text[_pos++] switch
        {
            '"' => '"',
            '\\' => '\\',
            '/' => '/',
            'b' => '\b',
            'f' => '\f',
            'n' => '\n',
            'r' => '\r',
            't' => '\t',
            'u' => ReadHex4(),
            var esc => throw new FormatException($"Invalid JSON escape '\\{esc}' at position {_pos - 1}."),
        };
    }

    private char ReadHex4()
    {
        if (_pos + 4 > text.Length) { throw new FormatException("Incomplete unicode escape."); }
        var hex = text.Substring(_pos, 4);
        if (hex.Trim().Length != 4 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
        {
            throw new FormatException($"Invalid unicode escape '\\u{hex}' at position {_pos}.");
        }
        _pos += 4;
        return (char)code;
    }
}
