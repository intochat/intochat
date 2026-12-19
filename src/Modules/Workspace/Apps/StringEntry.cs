namespace IntoChat.OS.Modules.Apps;

public sealed record StringEntry(string Name, string Value) : IComparable<StringEntry>
{
    public const int MaxTotal = 16 * 1024;
    public const int MaxEntries = 1024;

    public int CompareTo(StringEntry? other)
        => other is null ? 1 : string.Compare(Name, other.Name, StringComparison.Ordinal);

    public static StringEntry[] From(IEnumerable<KeyValuePair<string, string>>? entries)
        => entries is null ? [] : [.. entries.Select(static pair => new StringEntry(pair.Key, pair.Value))];

    public static Dictionary<string, string> ToMap(StringEntry[]? entries)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entries is null) { return map; }
        foreach (var entry in entries) { map[entry.Name] = entry.Value; }
        return map;
    }

    public static Dictionary<string, string> ToMap(StringEntry[]? entries, IReadOnlyDictionary<string, string>? legacy)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (legacy is not null)
        {
            foreach (var (key, value) in legacy) { map[key] = value; }
        }
        if (entries is not null)
        {
            foreach (var entry in entries) { map[entry.Name] = entry.Value; }
        }
        return map;
    }

    public static StringEntry[] Put(StringEntry[] entries, string name, string? value)
    {
        var updated = ToMap(entries);
        if (value is null) { updated.Remove(name); }
        else { updated[name] = value; }
        return [.. updated.Select(static p => new StringEntry(p.Key, p.Value)).OrderBy(static p => p)];
    }

    public static int TotalSize(StringEntry[] entries) => entries.Sum(static e => e.Name.Length + e.Value.Length);
}
