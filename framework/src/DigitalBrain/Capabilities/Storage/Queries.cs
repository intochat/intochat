namespace DigitalBrain.Capabilities.Storage;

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

public sealed record ListQuery(string? Cursor = null, int PageSize = 100, SortKey Sort = SortKey.FolderThenName, bool Descending = false)
{
    public const int MaxPageSize = 1000;

    public int PageSize { get; init => field = Clamp(value); } = Clamp(PageSize);

    public SortKey Sort
    {
        get;
        init => field = Defined(value);
    } = Defined(Sort);

    internal static int Clamp(int pageSize) => Math.Clamp(pageSize, 1, MaxPageSize);

    internal static T Defined<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Undefined value.");
}

public sealed record SearchQuery(string Text, SearchMode Mode = SearchMode.Name, ItemId? Within = null, string? Cursor = null, int PageSize = 100)
{
    public string Text
    {
        get;
        init => field = NotBlank(value);
    } = NotBlank(Text);

    public SearchMode Mode
    {
        get;
        init => field = ListQuery.Defined(value);
    } = ListQuery.Defined(Mode);

    public int PageSize { get; init => field = ListQuery.Clamp(value); } = ListQuery.Clamp(PageSize);

    private static string NotBlank(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return text;
    }
}
