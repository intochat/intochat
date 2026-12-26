namespace IntoChat.Capabilities.Storage;

public enum SortKey
{
    FolderThenName,

    Name,

    Modified,

    Size,
}

public enum SearchMode
{
    Name,
}

[GenerateSerializer, Immutable]
public sealed record ListQuery(
    [property: Id(0)] string? Cursor = null,
    int PageSize = 100,
    SortKey Sort = SortKey.FolderThenName,
    [property: Id(3)] bool Descending = false)
{
    public const int MaxPageSize = 1000;

    [Id(1)]
    public int PageSize { get; init => field = Clamp(value); } = Clamp(PageSize);

    [Id(2)]
    public SortKey Sort
    {
        get;
        init => field = Defined(value);
    } = Defined(Sort);

    internal static int Clamp(int pageSize) => Math.Clamp(pageSize, 1, MaxPageSize);

    internal static T Defined<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Undefined value.");
}

[GenerateSerializer, Immutable]
public sealed record SearchQuery(
    string Text,
    SearchMode Mode = SearchMode.Name,
    [property: Id(2)] ItemId? Within = null,
    [property: Id(3)] string? Cursor = null,
    int PageSize = 100)
{
    [Id(0)]
    public string Text
    {
        get;
        init => field = NotBlank(value);
    } = NotBlank(Text);

    [Id(1)]
    public SearchMode Mode
    {
        get;
        init => field = ListQuery.Defined(value);
    } = ListQuery.Defined(Mode);

    [Id(4)]
    public int PageSize { get; init => field = ListQuery.Clamp(value); } = ListQuery.Clamp(PageSize);

    private static string NotBlank(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return text;
    }
}
