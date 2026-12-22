using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public static class SelectionRefusals
{
    public const string SelectSignal = "control.select";

    internal static string? OfSelect(string signal, JsonElement? args, Func<string?, string?> refusal)
        => signal != SelectSignal ? null
            : refusal(args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null);

    public const string UnknownItem = "control.unknownItem";

    public const string SelectionOff = "control.selectionOff";
}

public sealed record TabStripItem(string Id, string Label, string? Icon = null, string? Badge = null);

public sealed record TabStripProps(
    IReadOnlyList<TabStripItem> Items,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedId = null,
    Command? OnSelect = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Items.Any(item => item.Id == id) ? null : SelectionRefusals.UnknownItem);

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    public bool Equals(TabStripProps? other) => other is not null && base.Equals(other) && SelectedId == other.SelectedId && Equals(OnSelect, other.OnSelect) && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SequenceHash.Of(Items));
}

public sealed record ComboBoxOption(string Id, string Label, string? Icon = null, string? Subtitle = null);

public sealed record ComboBoxProps(
    string Header,
    IReadOnlyList<ComboBoxOption> Options,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedId = null,
    Command? OnSelect = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Options.Any(option => option.Id == id) ? null : SelectionRefusals.UnknownItem);

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    public bool Equals(ComboBoxProps? other) => other is not null && base.Equals(other) && Header == other.Header && SelectedId == other.SelectedId && Equals(OnSelect, other.OnSelect) && Options.SequenceEqual(other.Options);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Header, SequenceHash.Of(Options));
}

public sealed record ListBoxItem(
    string Id,
    string Title,
    string? Subtitle = null,
    string? Group = null,
    string? Icon = null,
    string? Badge = null,
    string? BadgeTone = null);

[JsonConverter(typeof(JsonStringEnumConverter<ListSelectionMode>))]
public enum ListSelectionMode
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "WinUI SelectionMode wire enum member.")]
    Single,

    None,
}

public sealed record ListBoxProps(
    IReadOnlyList<ListBoxItem> Items,
    ListSelectionMode SelectionMode = ListSelectionMode.Single,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedId = null,
    Command? OnSelect = null,
    bool ShowAppIcons = false)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    public string? RefusalOf(string signal, JsonElement? args) => SelectionRefusals.OfSelect(signal, args, id => SelectionMode == ListSelectionMode.None
        ? SelectionRefusals.SelectionOff
        : Items.Any(item => item.Id == id) ? null : SelectionRefusals.UnknownItem);

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    public bool Equals(ListBoxProps? other) => other is not null && base.Equals(other) && SelectionMode == other.SelectionMode && SelectedId == other.SelectedId && ShowAppIcons == other.ShowAppIcons && Equals(OnSelect, other.OnSelect) && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectionMode, SequenceHash.Of(Items));
}

public sealed record SearchBoxProps(
    string Placeholder = "Search…",
    string? Value = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    Command? OnSearch = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SearchSignal = "control.search";

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSearch is { } search && signal == SearchSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("value", out var val) && val.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(search, "value", val)
                : null;
}

