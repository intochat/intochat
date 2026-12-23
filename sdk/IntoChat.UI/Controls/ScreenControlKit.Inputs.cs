using IntoChat.UI;

namespace IntoChat.Modules.UI.Controls;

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

    public NeuronRef Tabs(
        string key,
        IReadOnlyList<TabStripItem> items,
        string? selectedId = null,
        bool enabled = true,
        string? automationName = null,
        Command? onSelect = null)
        => _mount(typeof(ITabStripControl), key, new TabStripProps(items, enabled, automationName, selectedId, onSelect));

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
