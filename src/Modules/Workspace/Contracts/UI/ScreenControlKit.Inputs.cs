using DigitalBrain;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

public readonly partial struct ScreenControlKit
{
    private readonly Func<Type, string, ControlProps, NeuronRef> _mount;

    internal ScreenControlKit(Func<Type, string, ControlProps, NeuronRef> mount) => _mount = mount;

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

    public NeuronRef SearchBox(
        string key,
        string placeholder = "Search…",
        string? value = null,
        bool enabled = true,
        string? automationName = null,
        Command? onSearch = null)
        => _mount(typeof(ISearchBoxControl), key, new SearchBoxProps(placeholder, value, enabled, automationName, onSearch));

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

    public NeuronRef Expander(
        string key,
        string header,
        IReadOnlyList<Node> children,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IExpanderControl), key, new ExpanderProps(header, children, enabled, automationName));

    public NeuronRef Form(
        string key,
        IReadOnlyList<FormInput> fields,
        string submitLabel = "Submit",
        bool enabled = true,
        string? automationName = null,
        Command? onSubmit = null)
        => _mount(typeof(IFormControl), key, new FormProps(fields, submitLabel, enabled, automationName, onSubmit));

}
