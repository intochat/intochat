using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public sealed record KanbanColumnItem(string Id, string Title, string? Icon = null, int? WipLimit = null);

public sealed record KanbanCardItem(string Id, string ColumnId, string Title, string? Subtitle = null, string? Tag = null, string? Assignee = null);

public static class KanbanRefusals
{
    public const string MoveCardSignal = "control.moveCard";

    public const string UnknownCard = "control.unknownCard";

    public const string UnknownColumn = "control.unknownColumn";

    public const string IndexOutOfRange = "control.indexOutOfRange";

    public const string ColumnFull = "control.columnFull";
}

public sealed record KanbanProps(string Title, IReadOnlyList<KanbanColumnItem> Columns, IReadOnlyList<KanbanCardItem> Cards, bool IsEnabled = true,
    string? AutomationName = null, string? SelectedCardId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    public string? RefusalOf(string signal, JsonElement? args)
        => signal == KanbanRefusals.MoveCardSignal ? MoveRefusal(args is { ValueKind: JsonValueKind.Object } json ? json : null)
            : SelectionRefusals.OfSelect(signal, args, id => Cards.Any(card => card.Id == id) ? null : SelectionRefusals.UnknownItem);

    private string? MoveRefusal(JsonElement? move)
    {
        var card = Cards.FirstOrDefault(known => known.Id == StringOf(move, "cardId"));
        if (card is null) { return KanbanRefusals.UnknownCard; }
        var column = Columns.FirstOrDefault(known => known.Id == StringOf(move, "columnId"));
        if (column is null) { return KanbanRefusals.UnknownColumn; }
        var index = move is { } json && json.TryGetProperty("index", out var value) ? (value.TryGetInt32(out var number) ? number : -1) : 0;
        var others = Cards.Count(other => other.ColumnId == column.Id && other.Id != card.Id);
        if (index < 0 || index > others) { return KanbanRefusals.IndexOutOfRange; }
        return card.ColumnId != column.Id && column.WipLimit is { } limit && others >= limit ? KanbanRefusals.ColumnFull : null;
    }

    private static string? StringOf(JsonElement? json, string name)
        => json is { } value && value.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.String ? member.GetString() : null;

    public bool Equals(KanbanProps? other) => other is not null && base.Equals(other) && Title == other.Title && SelectedCardId == other.SelectedCardId
        && Columns.SequenceEqual(other.Columns) && Cards.SequenceEqual(other.Cards);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, SelectedCardId, SequenceHash.Of(Columns), SequenceHash.Of(Cards));
}

[JsonConverter(typeof(JsonStringEnumConverter<StepperStatus>))]
public enum StepperStatus
{
    Pending,

    Active,

    Done,

    Error,

    Skipped,
}

public sealed record StepperItem(string Id, string Label, StepperStatus Status = StepperStatus.Pending, string? Description = null);

public sealed record StepperProps(IReadOnlyList<StepperItem> Steps, string? Title = null, bool IsEnabled = true, string? AutomationName = null, string? ActiveStepId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Steps.Any(step => step.Id == id) ? null : SelectionRefusals.UnknownItem);

    public bool Equals(StepperProps? other) => other is not null && base.Equals(other) && Title == other.Title && ActiveStepId == other.ActiveStepId
        && Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, ActiveStepId, SequenceHash.Of(Steps));
}

public sealed record TreeItem(string Id, string Label, string? ParentId = null, string? Icon = null, bool IsFolder = false);

public static class TreeRefusals
{
    public const string ExpandNodeSignal = "control.expandNode";

    public const string NotAFolder = "control.notAFolder";
}

public sealed record TreeProps(IReadOnlyList<TreeItem> Nodes, bool IsEnabled = true, string? AutomationName = null, string? SelectedId = null,
    IReadOnlyList<string>? ExpandedIds = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    public string? RefusalOf(string signal, JsonElement? args)
    {
        if (signal != TreeRefusals.ExpandNodeSignal)
        {
            return SelectionRefusals.OfSelect(signal, args, id => Nodes.Any(node => node.Id == id) ? null : SelectionRefusals.UnknownItem);
        }
        var id = args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("id", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var node = Nodes.FirstOrDefault(known => known.Id == id);
        return node is null ? SelectionRefusals.UnknownItem
            : node.IsFolder || Nodes.Any(child => child.ParentId == node.Id) ? null : TreeRefusals.NotAFolder;
    }

    public bool Equals(TreeProps? other) => other is not null && base.Equals(other) && SelectedId == other.SelectedId && Nodes.SequenceEqual(other.Nodes)
        && (ExpandedIds is null ? other.ExpandedIds is null : other.ExpandedIds is not null && ExpandedIds.SequenceEqual(other.ExpandedIds));

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectedId, SequenceHash.Of(Nodes), ExpandedIds is null ? 0 : SequenceHash.Of(ExpandedIds));
}

