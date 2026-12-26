using Orleans;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

[GenerateSerializer, Alias("apps.string-entry")]
public sealed record StringEntry(
    [property: Id(0)] string Name,
    [property: Id(1)] string Value) : IComparable<StringEntry>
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
        foreach (var entry in entries)
        {
            if (entry is null || entry.Name is null) { continue; }
            map[entry.Name] = entry.Value ?? string.Empty;
        }
        return map;
    }

    public static Dictionary<string, string> ToMap(StringEntry[]? entries, IReadOnlyDictionary<string, string>? legacy)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (legacy is not null)
        {
            foreach (var (key, value) in legacy)
            {
                if (key is null) { continue; }
                map[key] = value ?? string.Empty;
            }
        }
        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (entry is null || entry.Name is null) { continue; }
                map[entry.Name] = entry.Value ?? string.Empty;
            }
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

    public static int TotalSize(StringEntry[] entries) => entries.Sum(static e => (e?.Name?.Length ?? 0) + (e?.Value?.Length ?? 0));
}
