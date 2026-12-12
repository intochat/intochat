using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>The refusal reasons of a selection routed to a child.</summary>
public static class SelectionRefusals
{
    /// <summary>The alias of the select command (<c>DigitalBrain.UI.Commands.Select</c>, which this assembly cannot reference).</summary>
    public const string SelectSignal = "control.select";

    // The refusal of a select command whose id `refusal` judges; other signals pass.
    internal static string? OfSelect(string signal, JsonElement? args, Func<string?, string?> refusal)
        => signal != SelectSignal ? null
            : refusal(args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null);

    /// <summary>The id names no item of the child's props.</summary>
    public const string UnknownItem = "control.unknownItem";

    /// <summary>The child's props allow no selection.</summary>
    public const string SelectionOff = "control.selectionOff";
}

/// <summary>An item of a tab strip.</summary>
/// <param name="Id">The id a selection names.</param>
/// <param name="Label">The tab's text.</param>
/// <param name="Icon">An optional icon name.</param>
/// <param name="Badge">An optional compact count or status badge.</param>
public sealed record TabStripItem(string Id, string Label, string? Icon = null, string? Badge = null);

/// <summary>The props of a tab strip: what its parent decides.</summary>
/// <param name="Items">The tabs, in order.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="SelectedId">Set when the parent owns the selection (a controlled control): drawn instead of the child's state, and a
/// Select only signals SelectionChanged; the child stores nothing. Null leaves the selection to the child.</param>
/// <param name="OnSelect">The parent's own command a selection is: runs on the parent (".") in the same call with <c>id</c> added.</param>
public sealed record TabStripProps(
    IReadOnlyList<TabStripItem> Items,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedId = null,
    Command? OnSelect = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Items.Any(item => item.Id == id) ? null : SelectionRefusals.UnknownItem);

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    /// <inheritdoc />
    public bool Equals(TabStripProps? other) => other is not null && base.Equals(other) && SelectedId == other.SelectedId && Equals(OnSelect, other.OnSelect) && Items.SequenceEqual(other.Items);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SequenceHash.Of(Items));
}

/// <summary>An option of a combo box.</summary>
/// <param name="Id">The id a selection names.</param>
/// <param name="Label">The option's text.</param>
/// <param name="Icon">An optional icon or BrandVisuals slug.</param>
/// <param name="Subtitle">An optional secondary description.</param>
public sealed record ComboBoxOption(string Id, string Label, string? Icon = null, string? Subtitle = null);

/// <summary>The props of a combo box: what its parent decides.</summary>
/// <param name="Header">The text above the box.</param>
/// <param name="Options">The options, in order.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the header.</param>
/// <param name="SelectedId">Set when the parent owns the selection (a controlled control): drawn instead of the child's state, and a
/// Select only signals SelectionChanged; the child stores nothing. Null leaves the selection to the child.</param>
/// <param name="OnSelect">The parent's own command a selection is: runs on the parent (".") in the same call with <c>id</c> added.</param>
public sealed record ComboBoxProps(
    string Header,
    IReadOnlyList<ComboBoxOption> Options,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedId = null,
    Command? OnSelect = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Options.Any(option => option.Id == id) ? null : SelectionRefusals.UnknownItem);

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    /// <inheritdoc />
    public bool Equals(ComboBoxProps? other) => other is not null && base.Equals(other) && Header == other.Header && SelectedId == other.SelectedId && Equals(OnSelect, other.OnSelect) && Options.SequenceEqual(other.Options);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Header, SequenceHash.Of(Options));
}

/// <summary>An item of a list box / navigation list (WinUI's ListView / NavigationView item anatomy).</summary>
/// <param name="Id">The id a selection names.</param>
/// <param name="Title">The item's main line.</param>
/// <param name="Subtitle">An optional muted second line.</param>
/// <param name="Group">The group the item belongs to: a header is drawn where the group changes from the item before; null draws none.</param>
/// <param name="Icon">Optional BrandVisuals app or connector slug (<c>aspire</c>, <c>photocraft</c>, <c>github</c>) or Lucide icon name.</param>
/// <param name="Badge">Optional trailing badge text (<c>Installed</c>, <c>v1.0.0</c>, <c>3</c>).</param>
/// <param name="BadgeTone">Semantic tone for <paramref name="Badge"/> (<c>neutral</c>, <c>accent</c>, <c>done</c>, <c>working</c>, <c>error</c>).</param>
public sealed record ListBoxItem(
    string Id,
    string Title,
    string? Subtitle = null,
    string? Group = null,
    string? Icon = null,
    string? Badge = null,
    string? BadgeTone = null);

/// <summary>Whether a list box lets a person select an item.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ListSelectionMode>))]
public enum ListSelectionMode
{
    /// <summary>One item can be selected.</summary>
#pragma warning disable CA1720 // WinUI's name for the mode; the wire value is "Single".
    Single,
#pragma warning restore CA1720

    /// <summary>Nothing can be selected: the list only shows its items.</summary>
    None,
}

/// <summary>The props of a list box: what its parent decides.</summary>
/// <param name="Items">The items, in order.</param>
/// <param name="SelectionMode">Single lets one item be selected; None refuses every selection (control.selectionOff).</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="SelectedId">Set when the parent owns the selection (a controlled control): drawn instead of the child's state, and a
/// Select only signals SelectionChanged; the child stores nothing. Null leaves the selection to the child.</param>
/// <param name="OnSelect">The parent's own command a selection is: runs on the parent (".") in the same call with <c>id</c> added.</param>
/// <param name="ShowAppIcons">True renders <see cref="ListBoxItem.Icon"/> as a full squircle <c>IcAppIcon</c> (for storefronts/catalogs); false renders compact navigation glyphs unless prefixed with <c>app:</c>, <c>brand:</c>, or <c>artcraft:</c>.</param>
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
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args) => SelectionRefusals.OfSelect(signal, args, id => SelectionMode == ListSelectionMode.None
        ? SelectionRefusals.SelectionOff
        : Items.Any(item => item.Id == id) ? null : SelectionRefusals.UnknownItem);

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSelect is { } select && signal == SelectionRefusals.SelectSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(select, "id", id)
                : null;

    /// <inheritdoc />
    public bool Equals(ListBoxProps? other) => other is not null && base.Equals(other) && SelectionMode == other.SelectionMode && SelectedId == other.SelectedId && ShowAppIcons == other.ShowAppIcons && Equals(OnSelect, other.OnSelect) && Items.SequenceEqual(other.Items);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectionMode, SequenceHash.Of(Items));
}

/// <summary>The props of a search box control neuron (WinUI's AutoSuggestBox / SearchBox).</summary>
/// <param name="Placeholder">Hint text drawn when the query is empty.</param>
/// <param name="Value">Controlled query text when the parent owns the query; null leaves the query to the child neuron.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to <paramref name="Placeholder"/>.</param>
/// <param name="OnSearch">The parent's own command a search query update is: runs on the parent (".") in the same call with <c>value</c> added.</param>
public sealed record SearchBoxProps(
    string Placeholder = "Search…",
    string? Value = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    Command? OnSearch = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SearchSignal = "control.search";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSearch is { } search && signal == SearchSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("value", out var val) && val.ValueKind == JsonValueKind.String
                ? CommandRedirects.With(search, "value", val)
                : null;
}

