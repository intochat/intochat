using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public readonly record struct StackBuilder
{
    private bool IsVertical { get; init; }
    private double GapSize { get; init; }
    private double PaddingSize { get; init; }
    private IReadOnlyList<double>? TrackExtents { get; init; }
    private IReadOnlyList<Node> ChildNodes { get; init; }

    internal StackBuilder(bool vertical, double gap, double padding, IReadOnlyList<Node?> children)
    {
        IsVertical = vertical;
        GapSize = gap;
        PaddingSize = padding;
        ChildNodes = FilterNulls(children);
    }

    public StackBuilder this[params Node?[] children] => this with { ChildNodes = FilterNulls(children) };

    public StackBuilder Gap(double gap) => this with { GapSize = gap };

    public StackBuilder Padding(double padding) => this with { PaddingSize = padding };

    public StackBuilder Extents(params double[] extents) => this with { TrackExtents = extents };

    public Node ToNode()
    {
        var children = ChildNodes ?? [];
        return IsVertical
            ? new Column(children) { Gap = GapSize, Padding = PaddingSize, Extents = TrackExtents }
            : new Row(children) { Gap = GapSize, Padding = PaddingSize, Extents = TrackExtents };
    }

    public static implicit operator Node(StackBuilder builder)
    {
        return builder.ToNode();
    }

    internal static IReadOnlyList<Node> FilterNulls(IEnumerable<Node?>? items)
        => items is null ? [] : [.. items.OfType<Node>()];
}

public readonly record struct GridBuilder
{
    private int ColumnCount { get; init; }
    private double GapSize { get; init; }
    private IReadOnlyList<Node> ChildNodes { get; init; }

    internal GridBuilder(int columns, double gap, IReadOnlyList<Node?> children)
    {
        ColumnCount = Math.Max(1, columns);
        GapSize = gap;
        ChildNodes = StackBuilder.FilterNulls(children);
    }

    public GridBuilder this[params Node?[] children] => this with { ChildNodes = StackBuilder.FilterNulls(children) };

    public GridBuilder Gap(double gap) => this with { GapSize = gap };

    public Node ToNode() => new Grid(Math.Max(1, ColumnCount), ChildNodes ?? [], GapSize);

    public static implicit operator Node(GridBuilder builder)
    {
        return builder.ToNode();
    }
}

public readonly record struct TextBuilder
{
    private string TextValue { get; init; }
    private string TextTone { get; init; }
    private bool IsTabular { get; init; }
    private bool IsMono { get; init; }
    private double? FontSize { get; init; }

    internal TextBuilder(string value, string tone = "neutral")
    {
        TextValue = value ?? string.Empty;
        TextTone = tone;
    }

    public TextBuilder Tone(string tone) => this with { TextTone = tone };

    public TextBuilder Muted() => this with { TextTone = "muted" };

    public TextBuilder Strong() => this with { TextTone = "strong" };

    public TextBuilder Tabular(bool tabular = true) => this with { IsTabular = tabular };

    public TextBuilder Mono(bool mono = true) => this with { IsMono = mono };

    public TextBuilder Size(double size) => this with { FontSize = size };

    public Node ToNode() => new Text(TextValue ?? string.Empty)
    {
        Tone = TextTone ?? "neutral",
        Tabular = IsTabular,
        Mono = IsMono,
        Size = FontSize,
    };

    public static implicit operator Node(TextBuilder builder)
    {
        return builder.ToNode();
    }
}
