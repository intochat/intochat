using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>A control neuron whose props are <typeparamref name="TProps"/>: it ties <c>Child&lt;TChild, TProps&gt;(key, props)</c> to the child's own props record.</summary>
/// <typeparam name="TProps">The props record the parent writes on the control's child node.</typeparam>
#pragma warning disable CA1040 // A marker: the constraint is the whole point.
public interface IControl<TProps> where TProps : ControlProps;
#pragma warning restore CA1040

/// <summary>
/// A control's props: the setup its parent decides, written on the child node in the parent's view (<c>Child&lt;TChild&gt;(key, props)</c>)
/// and re-rendered with the parent. The child neuron stores only what the user changes. A command routed through the parent to a child
/// whose props are disabled is refused with <see cref="Disabled"/>.
/// </summary>
/// <param name="IsEnabled">False draws the control disabled, and the parent refuses every command routed to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label or header, then the child key.</param>
public abstract record ControlProps(bool IsEnabled = true, string? AutomationName = null)
{
    /// <summary>The refusal reason of a command to a child whose props are disabled.</summary>
    public const string Disabled = "control.disabled";

    /// <summary>The refusal reason of a command sent to a screen's child by anything but its parent: a child takes commands only through its parent's gates.</summary>
    public const string NotFromParent = "control.notFromParent";
}

/// <summary>The props of a button control: what its parent decides.</summary>
/// <param name="Label">The text drawn on the button.</param>
/// <param name="Tone">The visual emphasis (e.g. primary, secondary, ghost, danger); null uses default.</param>
/// <param name="Icon">An optional icon name.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="Compact">True renders compact desktop toolbar density (`30px`).</param>
/// <param name="Tooltip">Optional hover hint or guard explanation.</param>
/// <param name="OnClick">The parent's own command a click is: the parent's Send runs it on the parent (".") in the same call, and the child is not reached.</param>
public sealed record ButtonProps(
    string Label,
    string? Tone = null,
    string? Icon = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool Compact = false,
    string? Tooltip = null,
    Command? OnClick = null,
    ButtonVariant? Variant = null,
    ControlSize? Size = null,
    bool IsLoading = false,
    string? Shortcut = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string ClickSignal = "control.click";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnClick is { } click && signal == ClickSignal ? click with { Target = "." } : null;
}

/// <summary>The props of a check box: what its parent decides.</summary>
/// <param name="Label">The text beside the box.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="IsOn">Set when the parent owns the value (a controlled control): drawn instead of the child's state, and a command
/// signals Toggled with the value it asks for, every time; the child stores nothing. Null leaves the value to the child.</param>
/// <param name="OnChange">The parent's own command a change is: runs on the parent (".") in the same call with <c>isOn</c> added.</param>
public sealed record CheckBoxProps(
    string Label,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool? IsOn = null,
    Command? OnChange = null) : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SetCheckedSignal = "control.setChecked";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}

/// <summary>The props of a toggle switch: what its parent decides.</summary>
/// <param name="Label">The header beside the switch.</param>
/// <param name="OnContent">The text shown while on; null shows none.</param>
/// <param name="OffContent">The text shown while off; null shows none.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="IsOn">Set when the parent owns the value (a controlled control): drawn instead of the child's state, and a command
/// signals Toggled with the value it asks for, every time; the child stores nothing. Null leaves the value to the child.</param>
/// <param name="OnChange">The parent's own command a change is, the way a button carries its command: the parent's Send runs it on
/// the parent (".") in the same call, with the value asked for added as <c>isOn</c>, and the child is not reached. Null routes the
/// change to the child, which signals Toggled (a parent that follows it reacts, which is never the person in person).</param>
public sealed record ToggleSwitchProps(
    string Label,
    string? OnContent = null,
    string? OffContent = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool? IsOn = null,
    Command? OnChange = null,
    bool Locked = false,
    string? LockedReason = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SetCheckedSignal = "control.setChecked";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}

/// <summary>
/// Props through which the parent answers a command routed to its child itself. The parent's Send asks them about every command after
/// <see cref="ICommandGate"/> and before the child is reached; a command they redirect runs on the parent (".") in the same call, as
/// the person's own press. A control whose change is an act of its parent (a consent switch, a form the parent submits) carries the
/// parent's command here, the way a button does, instead of the parent following the child's signal: a reaction is never the person
/// in person.
/// </summary>
public interface ICommandRedirect
{
    /// <summary>The parent's own command for <paramref name="signal"/> with <paramref name="args"/>, or null to pass it to the child.</summary>
    /// <param name="signal">The command's signal alias.</param>
    /// <param name="args">The command's arguments as wire JSON, if any.</param>
    Command? RedirectOf(string signal, JsonElement? args);
}

/// <summary>Builds the parent's own command a control's change is.</summary>
public static class CommandRedirects
{
    /// <summary><paramref name="command"/> addressed to the parent itself, its args with <paramref name="name"/> set to <paramref name="value"/>.</summary>
    public static Command With(Command command, string name, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var args = command.Args is { ValueKind: JsonValueKind.Object } given
            ? System.Text.Json.Nodes.JsonObject.Create(given) ?? []
            : [];
        args[name] = System.Text.Json.Nodes.JsonNode.Parse(value.GetRawText());
        // Read back from the node's own JSON text: no reflection-based serializer (trim and AOT safe).
        using var json = JsonDocument.Parse(args.ToJsonString());
        return new Command(".", command.Signal, json.RootElement.Clone());
    }
}

/// <summary>The props of an expander: what its parent decides.</summary>
/// <param name="Header">The always-visible header.</param>
/// <param name="Children">The content shown while expanded (data nodes).</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the header.</param>
public sealed record ExpanderProps(string Header, IReadOnlyList<Node> Children, bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName);

/// <summary>
/// Props that check a command routed to their child. The parent's Send asks them about every command before the child is reached, because
/// what the check needs (the items, the mode) is the parent's: the child stores only what the user changes.
/// </summary>
public interface ICommandGate
{
    /// <summary>The refusal reason of <paramref name="signal"/> with <paramref name="args"/>, or null to pass it to the child.</summary>
    /// <param name="signal">The command's signal alias.</param>
    /// <param name="args">The command's arguments as wire JSON, if any.</param>
    string? RefusalOf(string signal, JsonElement? args);
}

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

/// <summary>What a form field holds and how the client draws it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FormFieldKind>))]
public enum FormFieldKind
{
    /// <summary>One line of text.</summary>
    Text,

    /// <summary>Several lines of text.</summary>
    Multiline,

    /// <summary>A secret. The client stores the typed value in the person's vault (<c>POST /secrets/{owner}</c>) and the submit carries
    /// only the returned reference in <c>SecretRefs</c>, because a submit is a journaled command and signal. A secret field's key inside
    /// <c>Values</c> is refused (control.secretInValues).</summary>
    Secret,

    /// <summary>A number (invariant culture); an empty value is allowed.</summary>
    Number,
}

/// <summary>A field of a form.</summary>
/// <param name="Key">The key its value is submitted under.</param>
/// <param name="Label">The text above the field.</param>
/// <param name="Kind">What it holds; a <see cref="FormFieldKind.Secret"/> field is submitted as a vault reference, never as a value.</param>
/// <param name="Value">Set when the parent owns the value (a controlled field): drawn until the person types, and a form with any such
/// field stores nothing on submit, it only signals Submitted. Null draws the form's last submitted value.</param>
/// <param name="Placeholder">The hint shown while empty.</param>
/// <param name="MaxLength">The longest value the parent accepts; a longer submit is refused (control.tooLong).</param>
/// <param name="IsReadOnly">True draws the value without editing; a submit naming it is refused (control.readOnlyField).</param>
public sealed record FormInput(
    string Key,
    string Label,
    FormFieldKind Kind = FormFieldKind.Text,
    string? Value = null,
    string? Placeholder = null,
    int? MaxLength = null,
    bool IsReadOnly = false);

/// <summary>A submitted value a form keeps, as it draws it.</summary>
/// <param name="Key">The field's key.</param>
/// <param name="Value">The last submitted value.</param>
public sealed record FormValue(string Key, string Value);

/// <summary>The refusal reasons of a submit routed to a form child.</summary>
public static class FormRefusals
{
    /// <summary>The alias of the submit command (<c>DigitalBrain.UI.Commands.Submit</c>, which this assembly cannot reference).</summary>
    public const string SubmitSignal = "control.submit";

    /// <summary>A submitted key names no field of the child's props.</summary>
    public const string UnknownField = "control.unknownField";

    /// <summary>A submitted key names a read-only field.</summary>
    public const string ReadOnlyField = "control.readOnlyField";

    /// <summary>A submitted value is longer than its field's MaxLength.</summary>
    public const string TooLong = "control.tooLong";

    /// <summary>A number field's value is not a number.</summary>
    public const string NotANumber = "control.notANumber";

    /// <summary>A secret field's key is inside the submit's values: a secret travels only as a vault reference in <c>secretRefs</c>.</summary>
    public const string SecretInValues = "control.secretInValues";

    /// <summary>A <c>secretRefs</c> key names a field that is not a secret.</summary>
    public const string NotASecretField = "control.notASecretField";

    /// <summary>A <c>secretRefs</c> value is not a vault reference (<c>secret://{owner}/{name}</c>).</summary>
    public const string NotASecretReference = "control.notASecretReference";

    /// <summary>The prefix of a vault reference (<c>DigitalBrain.Capabilities.Secrets.SecretReferences</c>, which this assembly cannot reference).</summary>
    public const string ReferencePrefix = "secret://";

    /// <summary>The submit carries no values object.</summary>
    public const string NoValues = "control.noValues";
}

/// <summary>The props of a form: what its parent decides. The client keeps typed text until Submit, which carries every editable value at once.</summary>
/// <param name="Fields">The fields, in order.</param>
/// <param name="SubmitLabel">The submit button's text.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="OnSubmit">The parent's own command a submit is: the parent's Send runs it on the parent (".") in the same call, with the
/// submitted values added as <c>values</c>, and the child is not reached. Null routes the submit to the child, which signals Submitted.</param>
public sealed record FormProps(IReadOnlyList<FormInput> Fields, string SubmitLabel = "Submit", bool IsEnabled = true, string? AutomationName = null,
    Command? OnSubmit = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate, ICommandRedirect
{
    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnSubmit is { } submit && signal == FormRefusals.SubmitSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object
                ? CommandRedirects.With(submit, "values", values)
                : null;

    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
    {
        if (signal != FormRefusals.SubmitSignal) { return null; }
        if (args is not { ValueKind: JsonValueKind.Object } json || !json.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
        {
            return FormRefusals.NoValues;
        }
        foreach (var entry in values.EnumerateObject())
        {
            if (Fields.FirstOrDefault(field => field.Key == entry.Name) is not { } field) { return FormRefusals.UnknownField; }
            if (field.Kind == FormFieldKind.Secret) { return FormRefusals.SecretInValues; }
            if (field.IsReadOnly) { return FormRefusals.ReadOnlyField; }
            var value = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() ?? "" : entry.Value.GetRawText();
            if (field.MaxLength is { } max && value.Length > max) { return FormRefusals.TooLong; }
            if (field.Kind == FormFieldKind.Number && value.Length > 0
                && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                return FormRefusals.NotANumber;
            }
        }
        return SecretRefsRefusal(json);
    }

    private string? SecretRefsRefusal(JsonElement args)
    {
        if (!args.TryGetProperty("secretRefs", out var refs) || refs.ValueKind == JsonValueKind.Null) { return null; }
        if (refs.ValueKind != JsonValueKind.Object) { return FormRefusals.NotASecretReference; }
        foreach (var entry in refs.EnumerateObject())
        {
            if (Fields.FirstOrDefault(field => field.Key == entry.Name) is not { } field) { return FormRefusals.UnknownField; }
            if (field.Kind != FormFieldKind.Secret) { return FormRefusals.NotASecretField; }
            if (field.IsReadOnly) { return FormRefusals.ReadOnlyField; }
            if (entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not { } reference
                || !reference.StartsWith(FormRefusals.ReferencePrefix, StringComparison.Ordinal) || reference.Length <= FormRefusals.ReferencePrefix.Length)
            {
                return FormRefusals.NotASecretReference;
            }
        }
        return null;
    }

    /// <inheritdoc />
    public bool Equals(FormProps? other) => other is not null && base.Equals(other) && SubmitLabel == other.SubmitLabel && Fields.SequenceEqual(other.Fields);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SubmitLabel, SequenceHash.Of(Fields));
}

/// <summary>The refusal reasons of a command routed to a live chart child.</summary>
public static class ChartRefusals
{
    /// <summary>The alias of the replace command (<c>DigitalBrain.UI.Commands.Replace</c>, which this assembly cannot reference).</summary>
    public const string ReplaceSignal = "control.replace";

    /// <summary>The alias of the append command (<c>DigitalBrain.UI.Commands.Append</c>, which this assembly cannot reference).</summary>
    public const string AppendSignal = "control.append";

    /// <summary>The child's props name a chart kind the chart cannot draw.</summary>
    public const string UnknownKind = "control.unknownKind";

    /// <summary>The chart kinds: bar, line, area, pie.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["bar", "line", "area", "pie"];
}

/// <summary>The props of a live chart: what its parent decides. The chart owns the points.</summary>
/// <param name="Title">The chart's title.</param>
/// <param name="Kind">How it draws: bar, line, area or pie. Any other kind is refused (control.unknownKind) and the client draws an error.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
public sealed record LiveChartProps(string Title, string Kind = "bar", bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <summary>Whether <see cref="Kind"/> is one the chart can draw.</summary>
    [JsonIgnore]
    public bool KindIsKnown => ChartRefusals.Kinds.Contains(Kind, StringComparer.Ordinal);

    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => signal is ChartRefusals.ReplaceSignal or ChartRefusals.AppendSignal && !KindIsKnown ? ChartRefusals.UnknownKind : null;
}

/// <summary>A point of a live chart. The event id is how a feed's repeated delivery is recognised and ignored.</summary>
/// <param name="EventId">The id of the event the point came from; blank is never deduplicated.</param>
/// <param name="Label">The point's label.</param>
/// <param name="Value">The point's value.</param>
public sealed record LivePoint(string EventId, string Label, double Value);

/// <summary>The refusal reasons of a command routed to a query table child.</summary>
public static class TableRefusals
{
    /// <summary>The alias of the sort command (<c>DigitalBrain.UI.Commands.Sort</c>, which this assembly cannot reference).</summary>
    public const string SortSignal = "control.sort";

    /// <summary>The alias of the page command (<c>DigitalBrain.UI.Commands.Page</c>, which this assembly cannot reference).</summary>
    public const string PageSignal = "control.page";

    /// <summary>A sort names no column of the child's props.</summary>
    public const string UnknownColumn = "control.unknownColumn";

    /// <summary>The alias of the select-row command (<c>DigitalBrain.UI.Commands.SelectRow</c>, which this assembly cannot reference).</summary>
    public const string SelectRowSignal = "control.selectRow";

    /// <summary>A page number below 1.</summary>
    public const string PageOutOfRange = "control.pageOutOfRange";

    /// <summary>A row selection names no row of the child's props (a table that reads a source has none).</summary>
    public const string UnknownRow = "control.unknownRow";
}

/// <summary>A column of a query table: the id its rows are keyed by and the title drawn above it.</summary>
/// <param name="Id">The column id the source keys row values by.</param>
/// <param name="Title">The header text.</param>
public sealed record QueryTableColumn(string Id, string Title);

/// <summary>A row a parent gives a query table inline: its id and its cells.</summary>
/// <param name="Id">The row id a selection names; unique within the table.</param>
/// <param name="Cells">The cell texts, in the order of the table's columns; a missing cell draws empty.</param>
public sealed record QueryTableRow(string Id, IReadOnlyList<string> Cells)
{
    /// <inheritdoc />
    public bool Equals(QueryTableRow? other) => other is not null && Id == other.Id && Cells.SequenceEqual(other.Cells);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, SequenceHash.Of(Cells));
}

/// <summary>
/// The props of a query table: what its parent decides. The table owns only its query (filter, sort, page) and, unless the parent
/// owns it, the selected row. Its rows are either the parent's <see cref="Rows"/>, which the client filters, sorts and pages by the
/// table's query, or read from the source at <see cref="SourceAddress"/>; neither is stored.
/// </summary>
/// <param name="Title">The table's title.</param>
/// <param name="Columns">The columns to show, in order; a sort naming any other column is refused (control.unknownColumn).</param>
/// <param name="SourceAddress">The address of the neuron the rows are read from (a table source of the same brain); ignored when
/// <paramref name="Rows"/> is set.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
/// <param name="Rows">The rows, inline: for app-computed tables of up to a few hundred rows. Only inline rows can be selected; a
/// selection naming no row here is refused (control.unknownRow). Null reads the rows from the source.</param>
/// <param name="SelectedRowId">Set when the parent owns the selection (a controlled table): drawn instead of the table's state, and a
/// SelectRow only signals RowSelected; the table stores nothing. Null leaves the selection to the table.</param>
public sealed record QueryTableProps(string Title, IReadOnlyList<QueryTableColumn> Columns, string? SourceAddress = null, bool IsEnabled = true,
    string? AutomationName = null, IReadOnlyList<QueryTableRow>? Rows = null, string? SelectedRowId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
    {
        var json = args is { ValueKind: JsonValueKind.Object } value ? value : (JsonElement?)null;
        return signal switch
        {
            TableRefusals.SortSignal => json is { } sort && sort.TryGetProperty("column", out var column) && column.ValueKind == JsonValueKind.String
                && Columns.Any(known => known.Id == column.GetString()) ? null : TableRefusals.UnknownColumn,
            TableRefusals.PageSignal => json is { } page && page.TryGetProperty("number", out var number) && number.TryGetInt32(out var n) && n >= 1
                ? null : TableRefusals.PageOutOfRange,
            TableRefusals.SelectRowSignal => json is { } select && select.TryGetProperty("rowId", out var rowId) && rowId.ValueKind == JsonValueKind.String
                && Rows is { } rows && rows.Any(row => row.Id == rowId.GetString()) ? null : TableRefusals.UnknownRow,
            _ => null,
        };
    }

    /// <inheritdoc />
    public bool Equals(QueryTableProps? other) => other is not null && base.Equals(other) && Title == other.Title && SourceAddress == other.SourceAddress
        && SelectedRowId == other.SelectedRowId && Columns.SequenceEqual(other.Columns)
        && (Rows is null ? other.Rows is null : other.Rows is not null && Rows.SequenceEqual(other.Rows));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, SourceAddress, SelectedRowId, SequenceHash.Of(Columns), Rows is null ? 0 : SequenceHash.Of(Rows));
}

/// <summary>What a query table asks its source for: one page of the rows matching a filter, in an order.</summary>
/// <param name="Filter">The filter text; empty matches every row.</param>
/// <param name="SortBy">The column id to order by; null keeps the source's order.</param>
/// <param name="Descending">True orders largest first.</param>
/// <param name="Page">The page number, from 1.</param>
/// <param name="PageSize">The rows per page.</param>
public sealed record TableQuery(string Filter, string? SortBy, bool Descending, int Page, int PageSize = 50);

/// <summary>One page of a table source's rows and how many rows matched in all.</summary>
/// <param name="Rows">The page's rows: each maps a column id to its value.</param>
/// <param name="Total">How many rows matched the filter across every page.</param>
public sealed record TablePage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, int Total)
{
    /// <inheritdoc />
    public bool Equals(TablePage? other) => other is not null && Total == other.Total && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.Count == pair.Second.Count && pair.First.All(cell => pair.Second.TryGetValue(cell.Key, out var v) && v == cell.Value));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Rows.Count, Total);
}

/// <summary>One model choice shown in a chat composer's model picker.</summary>
/// <param name="Id">The canonical model id (e.g. "qwen3.5:4b", "gpt-5.4").</param>
/// <param name="Label">The clean display name for the person.</param>
/// <param name="Section">"local" or "cloud".</param>
/// <param name="Icon">The allowlisted brand icon key (e.g. "ollama"); null shows none.</param>
/// <param name="Abilities">Ability tags ("tools", "vision", "voice", "reasoning"); null when none.</param>
/// <param name="Available">False when the model cannot currently run (missing key or not installed).</param>
/// <param name="Note">Why an unavailable model cannot run; null when available.</param>
/// <param name="Progress">Optional download/install progress in [0, 1]; null when not installing.</param>
public sealed record ModelChoice(
    string Id,
    string Label,
    string Section,
    string? Icon = null,
    IReadOnlyList<string>? Abilities = null,
    bool Available = true,
    string? Note = null,
    double? Progress = null)
{
    /// <inheritdoc />
    public bool Equals(ModelChoice? other) => other is not null
        && Id == other.Id
        && Label == other.Label
        && Section == other.Section
        && Icon == other.Icon
        && Available == other.Available
        && Note == other.Note
        && Progress == other.Progress
        && SequenceEquals(Abilities, other.Abilities);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        Id, Label, Section, Icon, Available, Note, Progress,
        Abilities is null ? 0 : SequenceHash.Of(Abilities));

    private static bool SequenceEquals(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}

/// <summary>The props of a chat thread: what its parent decides. The thread owns the messages.</summary>
/// <param name="Placeholder">The composer's placeholder.</param>
/// <param name="CanSend">False draws the composer disabled (the parent is busy or paused).</param>
/// <param name="ActiveModelLabel">The model the next message goes to, as the user reads it, shown in the header model menu; null shows none.</param>
/// <param name="ActiveProviderIcon">The icon key of that model's brand; null shows none.</param>
/// <param name="Dictation">True offers dictation in the composer.</param>
/// <param name="Status">ready, working, paused or failed.</param>
/// <param name="Working">True draws the thread's stop button.</param>
/// <param name="EmptyText">The text drawn while the thread holds no message; null draws nothing.</param>
/// <param name="Error">An error no message carries, drawn under the messages; null draws none.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="Models">The choices offered by the header model menu; null or empty hides the menu.</param>
/// <param name="ActiveModelId">The canonical id of the active model; null when unset.</param>
/// <param name="Conversation">The conversation neuron key (e.g. "conversations/c-...") to watch for streaming deltas; null disables delta watching.</param>
/// <param name="ReadAloud">True draws a read-aloud action on replies.</param>
/// <param name="TalkConversation">The conversation a call talks to; null hides the header call button.</param>
/// <param name="ActiveContextLabel">Optional active artifact/app context name rendered as a 28px chip above the composer; null hides the chip.</param>
/// <param name="Waiting">Optional docked waiting prompt node (e.g., a ChoiceCardNode) rendered above the composer.</param>
/// <param name="Title">Who the thread is with, drawn in its header; null falls back to AutomationName, then "Chat".</param>
/// <param name="Presence">The line under the title (for example "online"); null draws none.</param>
/// <param name="AvatarKind">How the header avatar is drawn: "agent", "person", "room" or "squad"; null draws initials.</param>
public sealed record ChatThreadProps(string Placeholder = "Message", bool CanSend = true, string? ActiveModelLabel = null, string? ActiveProviderIcon = null,
    bool Dictation = false, string Status = "ready", bool Working = false, string? EmptyText = null, ChatThreadError? Error = null,
    bool IsEnabled = true, string? AutomationName = null, IReadOnlyList<ModelChoice>? Models = null, string? ActiveModelId = null,
    string? Conversation = null, bool ReadAloud = false, string? TalkConversation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ActiveContextLabel = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Node? Waiting = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Presence = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? AvatarKind = null)
    : ControlProps(IsEnabled, AutomationName)
{
    /// <summary>The reason a failed message draws when it carries none.</summary>
    public const string NoAnswer = "The model did not answer.";

    /// <summary>The most messages a thread draws; older ones stay held but are not drawn.</summary>
    public const int MaxDrawnMessages = 100;

    /// <summary>The most characters of message text a thread draws in all.</summary>
    public const int MaxDrawnChars = 1_000_000;

    /// <summary>The key of the thread's composer node.</summary>
    public const string ComposerKey = "composer";

    /// <summary>The key of the composer's per-conversation model picker target.</summary>
    public const string SelectModelKey = "composer-model";

    /// <summary>The key of the composer's pin-default model picker target.</summary>
    public const string PinModelKey = "composer-model-default";

    /// <summary>The key of the thread's stop button.</summary>
    public const string StopKey = "stop";

    /// <summary>The key of the error line's retry button.</summary>
    public const string ErrorRetryKey = "error-action";

    /// <summary>The key of a message's retry button.</summary>
    public static string RetryKeyOf(string id) => $"retry:{id}";

    /// <summary>The key of a completed reply's regenerate button.</summary>
    public static string RegenerateKeyOf(string id) => $"regenerate:{id}";

    /// <inheritdoc />
    public bool Equals(ChatThreadProps? other) => other is not null
        && IsEnabled == other.IsEnabled
        && AutomationName == other.AutomationName
        && Placeholder == other.Placeholder
        && CanSend == other.CanSend
        && ActiveModelLabel == other.ActiveModelLabel
        && ActiveProviderIcon == other.ActiveProviderIcon
        && Dictation == other.Dictation
        && Status == other.Status
        && Working == other.Working
        && EmptyText == other.EmptyText
        && Equals(Error, other.Error)
        && ActiveModelId == other.ActiveModelId
        && Conversation == other.Conversation
        && ReadAloud == other.ReadAloud
        && TalkConversation == other.TalkConversation
        && ActiveContextLabel == other.ActiveContextLabel
        && Equals(Waiting, other.Waiting)
        && Title == other.Title
        && Presence == other.Presence
        && AvatarKind == other.AvatarKind
        && SequenceEquals(Models, other.Models);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsEnabled);
        hash.Add(AutomationName);
        hash.Add(Placeholder);
        hash.Add(CanSend);
        hash.Add(ActiveModelLabel);
        hash.Add(ActiveProviderIcon);
        hash.Add(Dictation);
        hash.Add(Status);
        hash.Add(Working);
        hash.Add(EmptyText);
        hash.Add(Error);
        hash.Add(ActiveModelId);
        hash.Add(Conversation);
        hash.Add(ReadAloud);
        hash.Add(TalkConversation);
        hash.Add(ActiveContextLabel);
        hash.Add(Waiting);
        if (Models is not null) { hash.Add(SequenceHash.Of(Models)); }
        return hash.ToHashCode();
    }

    private static bool SequenceEquals(IReadOnlyList<ModelChoice>? a, IReadOnlyList<ModelChoice>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}

// Hashes a list's items in order with the same comparer SequenceEqual uses, so two lists of one length with different items hash apart.
internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }
}

/// <summary>A column of a kanban board.</summary>
/// <param name="Id">The id a move names.</param>
/// <param name="Title">The column's heading.</param>
/// <param name="Icon">An optional icon name.</param>
/// <param name="WipLimit">The most cards the column holds; a move into it from another column when it is full is refused
/// (control.columnFull). Null holds any number.</param>
public sealed record KanbanColumnItem(string Id, string Title, string? Icon = null, int? WipLimit = null);

/// <summary>A card of a kanban board.</summary>
/// <param name="Id">The id a move or a selection names.</param>
/// <param name="ColumnId">The column it is in; the props' card order is its order within that column.</param>
/// <param name="Title">The card's main line.</param>
/// <param name="Subtitle">An optional muted second line.</param>
/// <param name="Tag">An optional tag drawn as a pill.</param>
/// <param name="Assignee">An optional assignee name.</param>
public sealed record KanbanCardItem(string Id, string ColumnId, string Title, string? Subtitle = null, string? Tag = null, string? Assignee = null);

/// <summary>The refusal reasons of a command routed to a kanban child.</summary>
public static class KanbanRefusals
{
    /// <summary>The alias of the move command (<c>DigitalBrain.UI.Commands.MoveCard</c>, which this assembly cannot reference).</summary>
    public const string MoveCardSignal = "control.moveCard";

    /// <summary>A move names no card of the child's props.</summary>
    public const string UnknownCard = "control.unknownCard";

    /// <summary>A move names no column of the child's props.</summary>
    public const string UnknownColumn = "control.unknownColumn";

    /// <summary>A move's position is below 0 or past the target column's other cards.</summary>
    public const string IndexOutOfRange = "control.indexOutOfRange";

    /// <summary>A move from another column into a column that already holds its <see cref="KanbanColumnItem.WipLimit"/>.</summary>
    public const string ColumnFull = "control.columnFull";
}

/// <summary>
/// The props of a kanban board: what its parent decides. The columns and cards are the parent's and never stored by the board: a move
/// only signals CardMoved, and the parent moves the card in the props it renders next, so a refused move leaves the board drawn as it was.
/// </summary>
/// <param name="Title">The board's title.</param>
/// <param name="Columns">The columns, in order.</param>
/// <param name="Cards">The cards; within a column, in the order given.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
/// <param name="SelectedCardId">Set when the parent owns the selection (a controlled board): drawn instead of the board's state, and a
/// Select only signals SelectionChanged; the board stores nothing. Null leaves the selection to the board.</param>
public sealed record KanbanProps(string Title, IReadOnlyList<KanbanColumnItem> Columns, IReadOnlyList<KanbanCardItem> Cards, bool IsEnabled = true,
    string? AutomationName = null, string? SelectedCardId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => signal == KanbanRefusals.MoveCardSignal ? MoveRefusal(args is { ValueKind: JsonValueKind.Object } json ? json : null)
            : SelectionRefusals.OfSelect(signal, args, id => Cards.Any(card => card.Id == id) ? null : SelectionRefusals.UnknownItem);

    // The refusal of a move: the card and the column must be the props', the position within the column's other cards, and a full
    // column takes no card from another column.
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

    /// <inheritdoc />
    public bool Equals(KanbanProps? other) => other is not null && base.Equals(other) && Title == other.Title && SelectedCardId == other.SelectedCardId
        && Columns.SequenceEqual(other.Columns) && Cards.SequenceEqual(other.Cards);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, SelectedCardId, SequenceHash.Of(Columns), SequenceHash.Of(Cards));
}

/// <summary>Where a step of a stepper stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StepperStatus>))]
public enum StepperStatus
{
    /// <summary>Not started.</summary>
    Pending,

    /// <summary>Under way.</summary>
    Active,

    /// <summary>Finished.</summary>
    Done,

    /// <summary>Failed.</summary>
    Error,

    /// <summary>Passed over.</summary>
    Skipped,
}

/// <summary>A step of a stepper.</summary>
/// <param name="Id">The id a selection names.</param>
/// <param name="Label">The step's text.</param>
/// <param name="Status">Where the step stands; the client draws its badge from it.</param>
/// <param name="Description">An optional muted line under the label.</param>
public sealed record StepperItem(string Id, string Label, StepperStatus Status = StepperStatus.Pending, string? Description = null);

/// <summary>The props of a stepper: what its parent decides.</summary>
/// <param name="Steps">The steps, in order.</param>
/// <param name="Title">An optional title above the steps.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title, then the child key.</param>
/// <param name="ActiveStepId">Set when the parent owns the active step (a controlled stepper): drawn instead of the stepper's state, and
/// a Select only signals SelectionChanged; the stepper stores nothing. Null leaves the active step to the stepper.</param>
public sealed record StepperProps(IReadOnlyList<StepperItem> Steps, string? Title = null, bool IsEnabled = true, string? AutomationName = null, string? ActiveStepId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => SelectionRefusals.OfSelect(signal, args, id => Steps.Any(step => step.Id == id) ? null : SelectionRefusals.UnknownItem);

    /// <inheritdoc />
    public bool Equals(StepperProps? other) => other is not null && base.Equals(other) && Title == other.Title && ActiveStepId == other.ActiveStepId
        && Steps.SequenceEqual(other.Steps);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, ActiveStepId, SequenceHash.Of(Steps));
}

/// <summary>A node of a tree.</summary>
/// <param name="Id">The id a selection or an expansion names; unique within the tree.</param>
/// <param name="Label">The node's text.</param>
/// <param name="ParentId">The id of the folder it sits in; null places it at the top.</param>
/// <param name="Icon">An optional icon name; null draws a folder or a file icon.</param>
/// <param name="IsFolder">True when it can be expanded; a node other nodes sit in is a folder too.</param>
public sealed record TreeItem(string Id, string Label, string? ParentId = null, string? Icon = null, bool IsFolder = false);

/// <summary>The refusal reasons of a command routed to a tree child.</summary>
public static class TreeRefusals
{
    /// <summary>The alias of the expand-node command (<c>DigitalBrain.UI.Commands.ExpandNode</c>, which this assembly cannot reference).</summary>
    public const string ExpandNodeSignal = "control.expandNode";

    /// <summary>An expansion names a node that is no folder and holds no node.</summary>
    public const string NotAFolder = "control.notAFolder";
}

/// <summary>The props of a tree: what its parent decides.</summary>
/// <param name="Nodes">The nodes, each placed by its parent id; siblings in the order given.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="SelectedId">Set when the parent owns the selection (a controlled tree): drawn instead of the tree's state, and a Select
/// only signals SelectionChanged; the tree stores nothing. Null leaves the selection to the tree.</param>
/// <param name="ExpandedIds">Set when the parent owns the expanded folders, for example to open the tree to the selected node: drawn
/// instead of the tree's state, and an ExpandNode only signals NodeExpanded; the tree stores nothing. Null leaves them to the tree.</param>
public sealed record TreeProps(IReadOnlyList<TreeItem> Nodes, bool IsEnabled = true, string? AutomationName = null, string? SelectedId = null,
    IReadOnlyList<string>? ExpandedIds = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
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

    /// <inheritdoc />
    public bool Equals(TreeProps? other) => other is not null && base.Equals(other) && SelectedId == other.SelectedId && Nodes.SequenceEqual(other.Nodes)
        && (ExpandedIds is null ? other.ExpandedIds is null : other.ExpandedIds is not null && ExpandedIds.SequenceEqual(other.ExpandedIds));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectedId, SequenceHash.Of(Nodes), ExpandedIds is null ? 0 : SequenceHash.Of(ExpandedIds));
}

/// <summary>The refusal reasons of a command routed to a slider child.</summary>
public static class SliderRefusals
{
    /// <summary>The alias of the set-value command (<c>DigitalBrain.UI.Commands.SetValue</c>, which this assembly cannot reference).</summary>
    public const string SetValueSignal = "control.setValue";

    /// <summary>A value that is no number or lies outside the child's props' range.</summary>
    public const string OutOfRange = "control.outOfRange";
}

/// <summary>The props of a slider: what its parent decides.</summary>
/// <param name="Label">The text above the slider.</param>
/// <param name="Min">The smallest value.</param>
/// <param name="Max">The largest value; a SetValue outside [Min, Max] is refused (control.outOfRange).</param>
/// <param name="Step">The distance between the values the client snaps to; 0 or less snaps to a hundredth of the range.</param>
/// <param name="Unit">Text drawn after the value, such as "%".</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="Value">Set when the parent owns the value (a controlled slider): drawn instead of the slider's state, except while the
/// person drags, and a SetValue only signals ValueChanged; the slider stores nothing. Null leaves the value to the slider.</param>
public sealed record SliderProps(string Label, double Min = 0, double Max = 100, double Step = 1, string Unit = "", bool IsEnabled = true,
    string? AutomationName = null, double? Value = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => signal != SliderRefusals.SetValueSignal ? null
            : args is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("value", out var value) && value.TryGetDouble(out var number)
                && number >= Min && number <= Max ? null : SliderRefusals.OutOfRange;
}
