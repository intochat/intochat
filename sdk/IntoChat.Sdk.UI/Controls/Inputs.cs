using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Sdk.UI.Controls;

public sealed record ComboBoxOption(string Id, string Label, string? Icon = null, string? Subtitle = null);

[JsonConverter(typeof(JsonStringEnumConverter<TextBoxKind>))]
public enum TextBoxKind
{
    Text,
    Search,
    Number,
    Secret,
    Multiline,
}

public sealed record TextBox : InputControl
{
    [JsonConstructor]
    public TextBox(
        string Key,
        string Label,
        TextBoxKind Kind = TextBoxKind.Text,
        string? Value = null,
        string? Placeholder = null,
        Command? OnSubmit = null,
        string? Helper = null,
        string? Error = null,
        bool LiveChange = false,
        bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Kind = Kind;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.OnSubmit = OnSubmit;
        this.Helper = Helper;
        this.Error = Error;
        this.LiveChange = LiveChange;
        this.Enabled = Enabled;
    }

    [JsonPropertyName("textBoxKind")]
    public TextBoxKind Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShortcutHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sealed { get; init; }

    public TextBox Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { OnSubmit = ScreenCommands.Sends(signal) };

    public TextBox Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { OnSubmit = command };
    }

    public TextBox SendsOnChange<TSignal>(TSignal signal) where TSignal : Signal
        => this with { LiveChange = true, OnChange = ScreenCommands.Sends(signal) };

    public TextBox WithOnChange<TSignal>(TSignal signal) where TSignal : Signal
        => this with { OnChange = ScreenCommands.Sends(signal) };

    public TextBox WithOnSubmit<TSignal>(TSignal signal) where TSignal : Signal
        => this with { OnSubmit = ScreenCommands.Sends(signal) };
}

public sealed record Toggle : InputControl
{
    [JsonConstructor]
    public Toggle(string Key, string Label, bool IsOn, Command OnToggle, string? Help = null, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.IsOn = IsOn;
        this.OnToggle = OnToggle;
        this.Help = Help;
        this.Enabled = Enabled;
    }

    public bool IsOn { get; init; }
    public Command OnToggle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Help { get; init; }
}

public sealed record CheckBox : InputControl
{
    [JsonConstructor]
    public CheckBox(string Key, string Label, bool IsOn, Command OnToggle, bool Enabled = true, bool Indeterminate = false)
        : base(Key)
    {
        this.Label = Label;
        this.IsOn = IsOn;
        this.OnToggle = OnToggle;
        this.Enabled = Enabled;
        this.Indeterminate = Indeterminate;
    }

    public bool IsOn { get; init; }
    public Command OnToggle { get; init; }
    public bool Indeterminate { get; init; }
}

public sealed record Slider : InputControl
{
    [JsonConstructor]
    public Slider(string Key, string Label, double Value, double Min, double Max, Command OnChange, double Step = 1, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Min = Min;
        this.Max = Max;
        this.OnChange = OnChange;
        this.Step = Step;
        this.Enabled = Enabled;
    }

    public double Value { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public Command OnChange { get; init; }
    public double Step { get; init; }
}

public sealed record Select : InputControl
{
    [JsonConstructor]
    public Select(string Key, string Label, string? SelectedId, IReadOnlyList<ComboBoxOption> Options, Command OnSelect, bool Enabled = true, bool Searchable = false, bool ShowLabel = true)
        : base(Key)
    {
        this.Label = Label;
        this.SelectedId = SelectedId;
        this.Options = Options;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Searchable = Searchable;
        this.ShowLabel = ShowLabel;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }
    public Command OnSelect { get; init; }
    public bool Searchable { get; init; }
    public bool ShowLabel { get; init; } = true;

    public bool Equals(Select? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && Options.SequenceEqual(other.Options);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectedId, Options.Count);
}

public sealed record InlineSave : InputControl
{
    [JsonConstructor]
    public InlineSave(
        string Key,
        string Label,
        string Value = "",
        string? Placeholder = null,
        Command? OnSave = null,
        bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.OnSave = OnSave;
        this.Enabled = Enabled;
    }

    public string Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSave { get; init; }
}

public sealed record FilterChipItem(string Id, string Label, bool Selected = false, int? Count = null, string? ColorHex = null);

public sealed record FilterChipBar : InputControl
{
    [JsonConstructor]
    public FilterChipBar(
        string Key,
        IReadOnlyList<FilterChipItem> Chips,
        Command OnToggle,
        Command? OnClearAll = null)
        : base(Key)
    {
        this.Chips = Chips;
        this.OnToggle = OnToggle;
        this.OnClearAll = OnClearAll;
    }

    public IReadOnlyList<FilterChipItem> Chips { get; init; }
    public Command OnToggle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnClearAll { get; init; }

    public bool Equals(FilterChipBar? other) =>
        other is not null
        && base.Equals(other)
        && SequenceHash.Equal(Chips, other.Chips)
        && Equals(OnToggle, other.OnToggle)
        && Equals(OnClearAll, other.OnClearAll);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SequenceHash.Of(Chips), OnToggle, OnClearAll);
}

public sealed record SearchBox : InputControl
{
    [JsonConstructor]
    public SearchBox(
        string Key,
        string? Value = null,
        string? Placeholder = null,
        string? ShortcutHint = null,
        bool LiveChange = false,
        Command? OnSubmit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.ShortcutHint = ShortcutHint;
        this.LiveChange = LiveChange;
        this.OnSubmit = OnSubmit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShortcutHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }

}

public sealed record PasswordBox : InputControl
{
    [JsonConstructor]
    public PasswordBox(
        string Key,
        string Label,
        string? Value = null,
        string? Placeholder = null,
        bool Sealed = false,
        bool Revealable = true,
        string? Helper = null,
        string? Error = null,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.Sealed = Sealed;
        this.Revealable = Revealable;
        this.Helper = Helper;
        this.Error = Error;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sealed { get; init; }


    public bool Revealable { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record PinInput : InputControl
{
    [JsonConstructor]
    public PinInput(
        string Key,
        int Length = 6,
        string? Value = null,
        string? Helper = null,
        string? Error = null,
        bool Masked = false,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Length = Length;
        this.Value = Value;
        this.Helper = Helper;
        this.Error = Error;
        this.Masked = Masked;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public int Length { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Masked { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record TextArea : InputControl
{
    [JsonConstructor]
    public TextArea(
        string Key,
        string Label,
        string? Value = null,
        string? Placeholder = null,
        int? MaxLength = null,
        int? MaxLines = null,
        string? Helper = null,
        string? Error = null,
        bool LiveChange = false,
        Command? OnSubmit = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.MaxLength = MaxLength;
        this.MaxLines = MaxLines;
        this.Helper = Helper;
        this.Error = Error;
        this.LiveChange = LiveChange;
        this.OnSubmit = OnSubmit;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLines { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }
}

public sealed record NumberBox : InputControl
{
    [JsonConstructor]
    public NumberBox(
        string Key,
        double Value,
        string? Label = null,
        double? Min = null,
        double? Max = null,
        double? Step = null,
        string? Unit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null)
        : base(Key)
    {
        this.Value = Value;
        this.Label = Label;
        this.Min = Min;
        this.Max = Max;
        this.Step = Step;
        this.Unit = Unit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
    }

    public double Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Min { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Max { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Step { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }

}

public sealed record TagInput : InputControl
{
    [JsonConstructor]
    public TagInput(
        string Key,
        IReadOnlyList<string> Tags,
        string? Label = null,
        string? Placeholder = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Tags = Tags;
        this.Label = Label;
        this.Placeholder = Placeholder;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public IReadOnlyList<string> Tags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }


    public bool Equals(TagInput? other) =>
        other is not null
        && base.Equals(other)
        && Placeholder == other.Placeholder
        && Equals(OnChange, other.OnChange)
        && SequenceHash.Equal(Tags, other.Tags);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Placeholder, OnChange, SequenceHash.Of(Tags));
}

public sealed record FileDropZone : InputControl
{
    [JsonConstructor]
    public FileDropZone(
        string Key,
        string Prompt,
        string? AcceptHint = null,
        string? BrowseLabel = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Prompt = Prompt;
        this.AcceptHint = AcceptHint;
        this.BrowseLabel = BrowseLabel;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public string Prompt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AcceptHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BrowseLabel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }
}

public sealed record RadioGroup : InputControl
{
    [JsonConstructor]
    public RadioGroup(
        string Key,
        IReadOnlyList<ComboBoxOption> Options,
        string? Label = null,
        string? SelectedId = null,
        bool Horizontal = false,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Options = Options;
        this.Label = Label;
        this.SelectedId = SelectedId;
        this.Horizontal = Horizontal;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Horizontal { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(RadioGroup? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Horizontal == other.Horizontal
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Options, other.Options);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), SelectedId, Horizontal, OnSelect, SequenceHash.Of(Options));
}

public sealed record SegmentedControl : InputControl
{
    [JsonConstructor]
    public SegmentedControl(
        string Key,
        IReadOnlyList<ComboBoxOption> Options,
        string? SelectedId = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true,
        ControlSize? Size = null)
        : base(Key)
    {
        this.Options = Options;
        this.SelectedId = SelectedId;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Size = Size;
    }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(SegmentedControl? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Options, other.Options);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), SelectedId, OnSelect, SequenceHash.Of(Options));
}

public sealed record RangeSlider : InputControl
{
    [JsonConstructor]
    public RangeSlider(
        string Key,
        double Start,
        double End,
        double Min,
        double Max,
        string? Label = null,
        double? Step = null,
        string? Prefix = null,
        string? Unit = null,
        Command? OnChange = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Start = Start;
        this.End = End;
        this.Min = Min;
        this.Max = Max;
        this.Label = Label;
        this.Step = Step;
        this.Prefix = Prefix;
        this.Unit = Unit;
        this.OnChange = OnChange;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    public double Start { get; init; }
    public double End { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Step { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Prefix { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnChange { get; init; }

}

public sealed record DatePicker : InputControl
{
    [JsonConstructor]
    public DatePicker(
        string Key,
        string? Label = null,
        string? ValueIso = null,
        IReadOnlyList<string>? Presets = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.ValueIso = ValueIso;
        this.Presets = Presets;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueIso { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Presets { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(DatePicker? other) =>
        other is not null
        && base.Equals(other)
        && ValueIso == other.ValueIso
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Presets, other.Presets);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), ValueIso, OnSelect, Presets is null ? 0 : SequenceHash.Of(Presets));
}

public sealed record TimePicker : InputControl
{
    [JsonConstructor]
    public TimePicker(
        string Key,
        string? Label = null,
        string? Value = null,
        IReadOnlyList<string>? Presets = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Presets = Presets;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Presets { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(TimePicker? other) =>
        other is not null
        && base.Equals(other)
        && Value == other.Value
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Presets, other.Presets);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Value, OnSelect, Presets is null ? 0 : SequenceHash.Of(Presets));
}

public sealed record ColorPicker : InputControl
{
    [JsonConstructor]
    public ColorPicker(
        string Key,
        string? Label = null,
        string? ValueHex = null,
        IReadOnlyList<string>? Swatches = null,
        int? OpacityPercent = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.ValueHex = ValueHex;
        this.Swatches = Swatches;
        this.OpacityPercent = OpacityPercent;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueHex { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Swatches { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OpacityPercent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(ColorPicker? other) =>
        other is not null
        && base.Equals(other)
        && ValueHex == other.ValueHex
        && OpacityPercent == other.OpacityPercent
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Swatches, other.Swatches);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), ValueHex, OpacityPercent, OnSelect, Swatches is null ? 0 : SequenceHash.Of(Swatches));
}

public sealed record ChatComposer : InputControl
{
    [JsonConstructor]
    public ChatComposer(
        string Key,
        string Mode,
        string? Value = null,
        string? Placeholder = null,
        string? ModelLabel = null,
        IReadOnlyList<string>? Attachments = null,
        string? VoiceStatus = null,
        Command? OnSubmit = null,
        Command? OnStop = null,
        Command? OnAttach = null,
        Command? OnSelectModel = null,
        bool Enabled = true,
        bool Visible = true,
        string? BrandAsset = null,
        Command? OnVoice = null,
        Node? PopoverContent = null,
        bool PopoverOpen = false,
        Command? OnDismissPopover = null,
        double? MaxWidth = 760,
        int DraftRevision = 0,
        Command? OnEditLast = null,
        Command? OnRemoveAttachment = null,
        string? VoiceError = null,
        Command? OnDismissVoiceError = null,
        bool VoiceActive = false)
        : base(Key)
    {
        this.Mode = Mode;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.ModelLabel = ModelLabel;
        this.Attachments = Attachments;
        this.VoiceStatus = VoiceStatus;
        this.OnSubmit = OnSubmit;
        this.OnStop = OnStop;
        this.OnAttach = OnAttach;
        this.OnSelectModel = OnSelectModel;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.BrandAsset = BrandAsset;
        this.OnVoice = OnVoice;
        this.PopoverContent = PopoverContent;
        this.PopoverOpen = PopoverOpen;
        this.OnDismissPopover = OnDismissPopover;
        this.MaxWidth = MaxWidth;
        this.DraftRevision = DraftRevision;
        this.OnEditLast = OnEditLast;
        this.OnRemoveAttachment = OnRemoveAttachment;
        this.VoiceError = VoiceError;
        this.OnDismissVoiceError = OnDismissVoiceError;
        this.VoiceActive = VoiceActive;
    }

    public string Mode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelLabel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Attachments { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceStatus { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnStop { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnAttach { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelectModel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BrandAsset { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnVoice { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Node? PopoverContent { get; init; }

    public bool PopoverOpen { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnDismissPopover { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxWidth { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DraftRevision { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnEditLast { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnRemoveAttachment { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceError { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnDismissVoiceError { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VoiceActive { get; init; }

    public bool Equals(ChatComposer? other) =>
        other is not null
        && base.Equals(other)
        && Mode == other.Mode
        && Value == other.Value
        && DraftRevision == other.DraftRevision
        && Placeholder == other.Placeholder
        && ModelLabel == other.ModelLabel
        && VoiceStatus == other.VoiceStatus
        && VoiceError == other.VoiceError
        && VoiceActive == other.VoiceActive
        && Equals(OnSubmit, other.OnSubmit)
        && Equals(OnStop, other.OnStop)
        && Equals(OnAttach, other.OnAttach)
        && Equals(OnRemoveAttachment, other.OnRemoveAttachment)
        && Equals(OnSelectModel, other.OnSelectModel)
        && Equals(OnDismissVoiceError, other.OnDismissVoiceError)
        && Equals(OnEditLast, other.OnEditLast)
        && SequenceHash.Equal(Attachments, other.Attachments);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(base.GetHashCode());
        hash.Add(Mode);
        hash.Add(Value);
        hash.Add(DraftRevision);
        hash.Add(Placeholder);
        hash.Add(ModelLabel);
        hash.Add(VoiceStatus);
        hash.Add(VoiceError);
        hash.Add(VoiceActive);
        hash.Add(OnSubmit);
        hash.Add(OnStop);
        hash.Add(OnAttach);
        hash.Add(OnRemoveAttachment);
        hash.Add(OnSelectModel);
        hash.Add(OnDismissVoiceError);
        hash.Add(Attachments is null ? 0 : SequenceHash.Of(Attachments));
        return hash.ToHashCode();
    }
}
