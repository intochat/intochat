using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Models;

[JsonConverter(typeof(JsonStringEnumConverter<FormFieldKind>))]
public enum FormFieldKind
{
    Text,
    Multiline,
    Secret,
    Number,
}

public sealed record FormInput(
    string Key,
    string Label,
    FormFieldKind Kind = FormFieldKind.Text,
    string? Value = null,
    string? Placeholder = null,
    int? MaxLength = null,
    bool IsReadOnly = false);

public sealed record FormValue(string Key, string Value);

public sealed record TabStripItem(string Id, string Label, string? Icon = null, string? Badge = null);

public sealed record ComboBoxOption(string Id, string Label, string? Icon = null, string? Subtitle = null);

public sealed record QueryTableColumn(string Id, string Title);

public sealed record TableQuery(string Filter, string? SortBy, bool Descending, int Page, int PageSize = 50);

public sealed record TablePage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, int Total);

internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }

    public static bool Equal<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}
