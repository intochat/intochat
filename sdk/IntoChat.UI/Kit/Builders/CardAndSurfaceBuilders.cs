
namespace IntoChat.UI;

public readonly record struct CardBuilder
{
    private string TitleText { get; init; }
    private string BodyText { get; init; }
    private IReadOnlyList<Node> ChildNodes { get; init; }
    private Node? HeaderNode { get; init; }
    private Node? FooterNode { get; init; }

    internal CardBuilder(string title, string body, IReadOnlyList<Node?> children)
    {
        TitleText = title ?? string.Empty;
        BodyText = body ?? string.Empty;
        ChildNodes = StackBuilder.FilterNulls(children);
    }

    public CardBuilder this[params Node?[] children] => this with { ChildNodes = StackBuilder.FilterNulls(children) };

    public CardBuilder Header(Node? header) => this with { HeaderNode = header };

    public CardBuilder Footer(Node? footer) => this with { FooterNode = footer };

    public Node ToNode() => new Card(TitleText ?? string.Empty, BodyText ?? string.Empty, ChildNodes ?? [], HeaderNode, FooterNode);

    public static implicit operator Node(CardBuilder builder)
    {
        return builder.ToNode();
    }
}

public readonly record struct SurfaceBuilder
{
    private string Kind { get; init; }
    private string? TitleText { get; init; }
    private string? SubtitleText { get; init; }
    private double PaddingSize { get; init; }
    private IReadOnlyList<Node> ChildNodes { get; init; }

    internal SurfaceBuilder(string kind, string? title, string? subtitle, double padding, IReadOnlyList<Node?> children)
    {
        Kind = kind;
        TitleText = title;
        SubtitleText = subtitle;
        PaddingSize = padding;
        ChildNodes = StackBuilder.FilterNulls(children);
    }

    public SurfaceBuilder this[params Node?[] children] => this with { ChildNodes = StackBuilder.FilterNulls(children) };

    public SurfaceBuilder Title(string title, string? subtitle = null)
        => this with { TitleText = title, SubtitleText = subtitle ?? SubtitleText };

    public SurfaceBuilder Padding(double padding) => this with { PaddingSize = padding };

    public Node ToNode() => new Surface(ChildNodes ?? [], Kind ?? SurfaceKind.Elevated, TitleText, SubtitleText, PaddingSize);

    public static implicit operator Node(SurfaceBuilder builder)
    {
        return builder.ToNode();
    }
}
