using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public sealed class PresentationAssertionException(string message) : Exception(message);

public sealed class PresentedView
{
    public PresentedView(string part, View? view)
    {
        Part = part;
        View = view;
        Nodes = view is null ? [] : [.. Walk(view.Root)];
    }

    public static PresentedView From(PublishedView published)
    {
        ArgumentNullException.ThrowIfNull(published);
        var view = (View?)RuntimeProtocol.Deserialize(published.View, typeof(View));
        return new PresentedView(published.Alias, view);
    }

    public string Part { get; }

    public View? View { get; }

    public bool IsSet => View is not null;

    public string? Title => View?.Title;

    public IReadOnlyList<Node> Nodes { get; }

    public IReadOnlyList<Entry> Entries => [.. Nodes.OfType<Collection>().SelectMany(collection => collection.Entries)];

    public IReadOnlyList<string> Texts =>
    [
        .. Nodes.SelectMany(node => node switch
        {
            Text text => [text.Value],
            Heading { Subtitle: { Length: > 0 } sub } heading => new[] { heading.Value, sub },
            Heading heading => [heading.Value],
            Button button => [button.Label],
            InfoBar info => new[] { info.Title, info.Message },
            Conversation conv => conv.Messages.Select(m => m.Text).Where(s => s.Length > 0).ToArray(),
            ErrorLineNode err => new[] { err.What, err.Detail ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            EmptyStateNode empty => new[] { empty.Title, empty.Body ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            MetricTileNode tile => new[] { tile.Title, tile.Value, tile.Delta ?? string.Empty, tile.StatusLabel ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            AppTileNode tile => [tile.Title],
            DiffCardNode diff => new[] { diff.Repo, diff.TargetBranch, diff.HeadSha }.Concat(diff.Files.Select(f => f.Path)).Where(s => s.Length > 0).ToArray(),
            ApprovalCardNode approval => new[] { approval.Title, approval.Summary, approval.Status, approval.SourceNeuronUri ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            DataTable table => new[] { table.Title, table.SourceNeuronUri ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            Chart chart => new[] { chart.Title, chart.SourceNeuronUri ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            RecordCardNode record => new[] { record.ObjectLabel, record.Name, record.Subtitle ?? string.Empty }.Where(s => s.Length > 0).ToArray(),
            BrainSceneNode scene => new[] { $"3D BrainScene ({scene.Nodes.Count} nodes, {scene.Synapses.Count} synapses)" }.Concat(scene.Nodes.Select(n => $"{n.Label} ({n.Uri})")).ToArray(),
            NeuronRef nref => [nref.NeuronUri],
            _ => Array.Empty<string>(),
        }),
    ];

    public IReadOnlyList<Field> Fields => [.. Nodes.OfType<Field>()];

    public IReadOnlyList<string> Ids => [.. Entries.Select(entry => entry.Id).Concat(Fields.Select(textField => textField.Name))];

    public object Find(string id)
        => (object?)Entries.FirstOrDefault(entry => entry.Id == id)
            ?? Fields.FirstOrDefault(textField => textField.Name == id)
            ?? throw new PresentationAssertionException(
                $"The {Part} view has no entry or field '{id}'. Ids: {(Ids.Count == 0 ? "(none)" : string.Join(", ", Ids))}{(IsSet ? string.Empty : "; the app has not presented its " + Part + " view")}.");

    public Entry Entry(string id)
        => Find(id) as Entry ?? throw new PresentationAssertionException($"'{id}' in the {Part} view is a field, not an entry.");

    public override string ToString() => View is null ? $"{Part}: (not set)" : $"{Part}: {View.Title} [{string.Join(", ", Ids)}]";

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        var children = node switch
        {
            Column column => column.Children,
            Row row => row.Children,
            Grid grid => grid.Children,
            SplitPane split => [split.Leading, split.Trailing],
            Surface surface => surface.Children,
            Card card => card.Children,
            AppShellNode shell => new Node?[] { shell.Sidebar, shell.Toolbar, shell.Body, shell.Inspector }.OfType<Node>(),
            Conversation conv => ConversationChildren(conv),
            ErrorLineNode { Action: { } action } => [action],
            EmptyStateNode { Suggestions: { } suggestions } => suggestions,
            MetricTileNode { Actions: { } actions } => actions,
            _ => [],
        };
        foreach (var child in children.SelectMany(Walk)) { yield return child; }
    }

    private static IEnumerable<Node> ConversationChildren(Conversation conv)
    {
        foreach (var message in conv.Messages)
        {
            if (message.Cards is { } cards)
            {
                foreach (var card in cards) { yield return card; }
            }
            if (message.Retry is { } retry) { yield return retry; }
        }
        if (conv.Waiting is { } waiting) { yield return waiting; }
        if (conv.Error is { } error) { yield return error; }
        if (conv.Stop is { } stop) { yield return stop; }
        if (conv.Empty is { } empty) { yield return empty; }
    }
}
