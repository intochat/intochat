using DigitalBrain;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>
/// Ergonomic WinUI-grade Neuron UI Kit control helpers for any <see cref="Screen{TState}"/> (and <c>AggregateScreen&lt;TState&gt;</c>):
/// mounts first-class <c>ControlNeuron&lt;TState, TProps&gt;</c> children with optional
/// <see cref="ICommandRedirect"/> bindings (<c>OnClick</c>, <c>OnSelect</c>, <c>OnChange</c>, <c>OnSearch</c>, <c>OnSubmit</c>)
/// so apps author pure Neuron UI without <c>FollowChild</c> or delegate-tuple boilerplate.
/// </summary>
public readonly partial struct ScreenControlKit
{
    private readonly Func<Type, string, ControlProps, NeuronRef> _mount;

    internal ScreenControlKit(Func<Type, string, ControlProps, NeuronRef> mount) => _mount = mount;

    /// <summary>Mounts an <see cref="IButtonControl"/> neuron.</summary>
    public NeuronRef Button(
        string key,
        string label,
        string? icon = null,
        string? tone = null,
        bool compact = false,
        bool enabled = true,
        string? tooltip = null,
        string? automationName = null,
        Command? onClick = null,
        ButtonVariant? variant = null,
        ControlSize? size = null,
        bool loading = false,
        string? shortcut = null)
        => _mount(typeof(IButtonControl), key, new ButtonProps(label, tone, icon, enabled, automationName, compact, tooltip, onClick, variant, size, loading, shortcut));

    /// <summary>Mounts an <see cref="ISearchBoxControl"/> neuron with inline clear and instant query redirect.</summary>
    public NeuronRef SearchBox(
        string key,
        string placeholder = "Search…",
        string? value = null,
        bool enabled = true,
        string? automationName = null,
        Command? onSearch = null)
        => _mount(typeof(ISearchBoxControl), key, new SearchBoxProps(placeholder, value, enabled, automationName, onSearch));

    /// <summary>Mounts an <see cref="ITabStripControl"/> segmented/underline tab neuron.</summary>
    [DesignComponent(
        "Control/Segmented",
        flutterSymbol: "UiSegmentedControl",
        csharpSnippet: """ui.Tabs(key, items, selectedId: activeId, onSelect: onSelect)""",
        flutterTemplate: """UiSegmentedControl(value: activeId, segments: items, onChanged: onSelect)""")]
    [DesignComponent(
        "Control/Tabs",
        flutterSymbol: "UiMixTabs",
        csharpSnippet: """ui.Tabs(key, tabs, selectedId: activeTabId)""",
        flutterTemplate: """UiMixTabs(labels: labels, index: activeIndex, onChanged: onSelect)""",
        CatalogKind = "tabStrip")]
    public NeuronRef Tabs(
        string key,
        IReadOnlyList<TabStripItem> items,
        string? selectedId = null,
        bool enabled = true,
        string? automationName = null,
        Command? onSelect = null)
        => _mount(typeof(ITabStripControl), key, new TabStripProps(items, enabled, automationName, selectedId, onSelect));

    /// <summary>Mounts an <see cref="IComboBoxControl"/> select dropdown neuron.</summary>
    [DesignComponent(
        "Control/Combobox",
        flutterSymbol: "UiMixCombobox",
        csharpSnippet: """ui.Select(key, header, options, selectedId: selectedId)""",
        flutterTemplate: """UiMixCombobox(value: selected, items: items, onChanged: onSelect)""")]
    [DesignComponent(
        "Control/Select",
        flutterSymbol: "UiMixSelect",
        csharpSnippet: """ui.Select(key, header, options, selectedId: selectedId)""",
        flutterTemplate: """UiMixSelect(value: selected, items: items, onChanged: onSelect)""",
        CatalogKind = "comboBox")]
    public NeuronRef Select(
        string key,
        string header,
        IReadOnlyList<ComboBoxOption> options,
        string? selectedId = null,
        bool enabled = true,
        string? automationName = null,
        Command? onSelect = null)
        => _mount(typeof(IComboBoxControl), key, new ComboBoxProps(header, options, enabled, automationName, selectedId, onSelect));

    /// <summary>Mounts an <see cref="IListBoxControl"/> icon-rich navigation or catalog list neuron.</summary>
    [DesignComponent(
        "Control/Radio",
        flutterSymbol: "UiMixRadio",
        csharpSnippet: """ui.ListView(key, items, selectedId: selectedId, onSelect: onSelect)""",
        flutterTemplate: """UiMixRadio(value: id, groupValue: current, onChanged: onSelect)""",
        CatalogKind = "listBox")]
    public NeuronRef ListView(
        string key,
        IReadOnlyList<ListBoxItem> items,
        string? selectedId = null,
        bool showAppIcons = false,
        ListSelectionMode selectionMode = ListSelectionMode.Single,
        bool enabled = true,
        string? automationName = null,
        Command? onSelect = null)
        => _mount(typeof(IListBoxControl), key, new ListBoxProps(items, selectionMode, enabled, automationName, selectedId, onSelect, showAppIcons));

    /// <summary>Mounts an <see cref="IToggleSwitchControl"/> neuron.</summary>
    [DesignComponent(
        "Control/Switch",
        flutterSymbol: "UiMixToggle",
        csharpSnippet: """ui.Toggle(key, label, isOn: isOn, locked: isLocked, lockedReason: reason)""",
        flutterTemplate: """UiMixToggle(value: isOn, locked: isLocked, lockedReason: reason, onChanged: onToggle)""",
        CatalogKind = "toggleSwitch")]
    public NeuronRef Toggle(
        string key,
        string label,
        bool? isOn = null,
        string? onContent = null,
        string? offContent = null,
        bool enabled = true,
        string? automationName = null,
        Command? onChange = null,
        bool locked = false,
        string? lockedReason = null)
        => _mount(typeof(IToggleSwitchControl), key, new ToggleSwitchProps(label, onContent, offContent, enabled, automationName, isOn, onChange, locked, lockedReason));

    /// <summary>Mounts an <see cref="ICheckBoxControl"/> neuron.</summary>
    [DesignComponent(
        "Control/Checkbox",
        flutterSymbol: "UiMixCheckbox",
        csharpSnippet: """ui.CheckBox(key, label, isOn: isChecked, onChange: onToggle)""",
        flutterTemplate: """UiMixCheckbox(value: isChecked, onChanged: onToggle)""",
        CatalogKind = "checkBox")]
    public NeuronRef CheckBox(
        string key,
        string label,
        bool? isOn = null,
        bool enabled = true,
        string? automationName = null,
        Command? onChange = null)
        => _mount(typeof(ICheckBoxControl), key, new CheckBoxProps(label, enabled, automationName, isOn, onChange));

    /// <summary>Mounts an <see cref="IExpanderControl"/> disclosure neuron.</summary>
    public NeuronRef Expander(
        string key,
        string header,
        IReadOnlyList<Node> children,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IExpanderControl), key, new ExpanderProps(header, children, enabled, automationName));

    /// <summary>Mounts an <see cref="IFormControl"/> validated form neuron.</summary>
    public NeuronRef Form(
        string key,
        IReadOnlyList<FormInput> fields,
        string submitLabel = "Submit",
        bool enabled = true,
        string? automationName = null,
        Command? onSubmit = null)
        => _mount(typeof(IFormControl), key, new FormProps(fields, submitLabel, enabled, automationName, onSubmit));

}
