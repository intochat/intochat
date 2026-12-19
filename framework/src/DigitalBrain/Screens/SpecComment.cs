using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace DigitalBrain.Screens;

#if DIGITALBRAIN_ANALYZERS
internal
#else
public
#endif
enum AppRole
{
    Shell,
    Default,
    Optional,
    Example,
}

#if DIGITALBRAIN_ANALYZERS
internal
#else
public
#endif
sealed class SpecCommentError
{
    public SpecCommentError(int line, string message)
    {
        Line = line;
        Message = message;
    }

    public int Line { get; }
    public string Message { get; }

    public override string ToString() => Line > 0 ? "line " + Line.ToString(CultureInfo.InvariantCulture) + ": " + Message : Message;
}

#if DIGITALBRAIN_ANALYZERS
internal
#else
public
#endif
sealed class SpecComment
{
    public const int MaxLength = 64 * 1024;
    private static readonly string[] InvokeVerbs = ["invoking", "invokes", "invoke", "posts", "requests", "requesting"];

    private SpecComment(string text, string? title, string description, AppRole? role, bool? shipped, IList<string> operations,
        bool operationsDeclared, IList<string> scenarios, IList<SpecCommentError> errors)
    {
        Text = text;
        Title = title;
        Description = description;
        Role = role;
        Shipped = shipped;
        Operations = new ReadOnlyCollection<string>(operations);
        OperationsDeclared = operationsDeclared;
        Scenarios = new ReadOnlyCollection<string>(scenarios);
        Errors = new ReadOnlyCollection<SpecCommentError>(errors);
    }

    public string Text { get; }
    public string? Title { get; }
    public string Description { get; }
    public AppRole? Role { get; }
    public bool? Shipped { get; }
    public IReadOnlyList<string> Operations { get; }
    public bool OperationsDeclared { get; }
    public IReadOnlyList<string> Scenarios { get; }
    public IReadOnlyList<SpecCommentError> Errors { get; }

    [SuppressMessage("Design", "CA1510:Use ArgumentNullException.ThrowIfNull", Justification = "Shared with netstandard2.0 analyzer.")]
    public static string NormalizeOperation(string name)
    {
        if (name is null) { throw new ArgumentNullException(nameof(name)); }
        var text = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (c == '-' || c == '_' || char.IsWhiteSpace(c)) { continue; }
            _ = text.Append(char.ToLowerInvariant(c));
        }
        return text.ToString();
    }

    public bool Describes(string operation)
    {
        var key = NormalizeOperation(operation);
        foreach (var described in Operations) { if (described == key) { return true; } }
        if (OperationsDeclared) { return false; }
        foreach (var quoted in Quoted(Text)) { if (NormalizeOperation(quoted) == key) { return true; } }
        return false;
    }

    [SuppressMessage("Design", "CA1510:Use ArgumentNullException.ThrowIfNull", Justification = "Shared with netstandard2.0 analyzer.")]
    [SuppressMessage("Performance", "CA1865:Use char overload", Justification = "Shared with netstandard2.0 analyzer.")]
    [SuppressMessage("Globalization", "CA1307:Specify StringComparison", Justification = "Shared with netstandard2.0 analyzer.")]
    public static SpecComment Parse(string text)
    {
        if (text is null) { throw new ArgumentNullException(nameof(text)); }
        var state = new ParseState();
        if (text.Length > MaxLength)
        {
            state.Errors.Add(new SpecCommentError(0, "the spec comment is longer than 64 KiB; the rest is not read"));
            text = text.Substring(0, MaxLength);
        }
        text = text.Replace("\r\n", "\n");
        var lines = text.Split('\n');
        for (var n = 0; n < lines.Length; n++) { ParseLine(lines[n].Trim(), n + 1, ref state); }
        if (!state.Declared) { foreach (var name in Invoked(text)) { if (!state.Operations.Contains(name)) { state.Operations.Add(name); } } }
        return new SpecComment(text, state.Title, state.Description.ToString().Trim(), state.Role, state.Shipped, state.Operations, state.Declared, state.Scenarios, state.Errors);
    }

    private struct ParseState
    {
        public string? Title;
        public AppRole? Role;
        public bool? Shipped;
        public bool RoleSeen;
        public bool ShippedSeen;
        public bool Declared;
        public bool InSections;
        public readonly List<string> Operations = new List<string>();
        public readonly List<string> Scenarios = new List<string>();
        public readonly List<SpecCommentError> Errors = new List<SpecCommentError>();
        public readonly StringBuilder Description = new StringBuilder();
        public ParseState() { }
    }

    private static void ParseLine(string line, int number, ref ParseState state)
    {
        if (line.StartsWith("## ", StringComparison.Ordinal))
        {
            state.InSections = true;
            var heading = line.Substring(3).Trim();
            if (heading.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)) { state.Scenarios.Add(heading.Substring("Scenario:".Length).Trim()); }
            return;
        }
        if (state.InSections) { return; }
        if (state.Title is null && line.StartsWith("# ", StringComparison.Ordinal)) { state.Title = line.Substring(2).Trim(); return; }
        if (ParseHeader(line, number, ref state)) { return; }
        if (state.Description.Length > 0 || line.Length > 0) { _ = state.Description.Append(line).Append('\n'); }
    }

    private static bool ParseHeader(string line, int number, ref ParseState state)
    {
        if (Header(line, "Role", out var roleText))
        {
            if (state.RoleSeen) { state.Errors.Add(new SpecCommentError(number, "Role is declared twice")); return true; }
            state.RoleSeen = true;
            if (ParseRole(roleText, out var parsed)) { state.Role = parsed; }
            else { state.Errors.Add(new SpecCommentError(number, "Role is not one of Shell, Default, Optional, Example")); }
            return true;
        }
        if (Header(line, "Shipped", out var shippedText))
        {
            if (state.ShippedSeen) { state.Errors.Add(new SpecCommentError(number, "Shipped is declared twice")); return true; }
            state.ShippedSeen = true;
            if (string.Equals(shippedText, "true", StringComparison.Ordinal)) { state.Shipped = true; }
            else if (string.Equals(shippedText, "false", StringComparison.Ordinal)) { state.Shipped = false; }
            else { state.Errors.Add(new SpecCommentError(number, "Shipped is not true or false")); }
            return true;
        }
        if (Header(line, "Operations", out var opsText))
        {
            if (state.Declared) { state.Errors.Add(new SpecCommentError(number, "Operations is declared twice")); return true; }
            state.Declared = true;
            foreach (var part in opsText.Split(',')) { var n = NormalizeOperation(part.Trim().Trim('`', '"')); if (n.Length > 0 && !state.Operations.Contains(n)) { state.Operations.Add(n); } }
            return true;
        }
        return false;
    }

    private static bool Header(string line, string name, out string value)
    {
        value = string.Empty;
        if (line.Length <= name.Length || !line.StartsWith(name, StringComparison.Ordinal) || line[name.Length] != ':') { return false; }
        value = line.Substring(name.Length + 1).Trim();
        return true;
    }

    private static bool ParseRole(string text, out AppRole role)
    {
        switch (text)
        {
            case "Shell": role = AppRole.Shell; return true;
            case "Default": role = AppRole.Default; return true;
            case "Optional": role = AppRole.Optional; return true;
            case "Example": role = AppRole.Example; return true;
            default: role = default; return false;
        }
    }

    private static IEnumerable<string> Invoked(string text)
    {
        var lower = text.ToLowerInvariant();
        foreach (var verb in InvokeVerbs)
        {
            var at = 0;
            while ((at = lower.IndexOf(verb, at, StringComparison.Ordinal)) >= 0)
            {
                var start = at + verb.Length;
                at = start;
                if (start - verb.Length > 0 && char.IsLetter(lower[start - verb.Length - 1])) { continue; }
                var i = start;
                while (i < text.Length && text[i] == ' ') { i++; }
                if (i == start || i >= text.Length || (text[i] != '"' && text[i] != '`')) { continue; }
                var close = text.IndexOf(text[i], i + 1);
                if (close < 0) { continue; }
                var name = NormalizeOperation(text.Substring(i + 1, close - i - 1));
                if (name.Length > 0 && IsName(name)) { yield return name; }
            }
        }
    }

    [SuppressMessage("Performance", "CA1861:Avoid constant arrays as arguments", Justification = "Shared with netstandard2.0 analyzer.")]
    private static IEnumerable<string> Quoted(string text)
    {
        var at = 0;
        while (at < text.Length)
        {
            var open = text.IndexOfAny(new[] { '"', '`' }, at);
            if (open < 0) { yield break; }
            var close = text.IndexOf(text[open], open + 1);
            if (close < 0) { yield break; }
            yield return text.Substring(open + 1, close - open - 1);
            at = close + 1;
        }
    }

    private static bool IsName(string name)
    {
        foreach (var c in name) { if (!char.IsLetterOrDigit(c)) { return false; } }
        return true;
    }
}
